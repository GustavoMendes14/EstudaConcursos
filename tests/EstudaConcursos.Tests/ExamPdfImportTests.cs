using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class ExamPdfImportTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new StudyDbContext(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection)
            .ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>().Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(
            new User { Id = "alice", UserName = "alice", NormalizedUserName = "ALICE" },
            new User { Id = "bob", UserName = "bob", NormalizedUserName = "BOB" });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await db.DisposeAsync();
        await connection.DisposeAsync();
    }

    private async Task<ExamNotice> CreateContest(string userId, string title = "Concurso VUNESP")
    {
        var notice = new ExamNotice
        {
            UserId = userId,
            Title = title,
            FileName = "edital.pdf",
            StorageName = Guid.NewGuid().ToString("N") + ".pdf",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            Role = "Guarda Civil Municipal",
            Board = "VUNESP"
        };
        db.Notices.Add(notice);
        await db.SaveChangesAsync();
        return notice;
    }

    private (ExamPdfImportService Service, MemoryFileStorage Storage, FakePdfExtractor Extractor, FakeAiClient Ai, TopicService Topics, QuestionService Questions, JobService Jobs)
        CreateSuite(bool aiConfigured = true)
    {
        var storage = new MemoryFileStorage();
        var extractor = new FakePdfExtractor();
        var ai = new FakeAiClient { Configured = aiConfigured };
        var notices = new NoticeRepository(db);
        var topics = new TopicService(new TopicRepository(db), db, notices);
        var questions = new QuestionService(new QuestionRepository(db), new TopicRepository(db), db, topics, notices);
        var jobs = new JobService(new JobRepository(db), db, ai);
        var service = new ExamPdfImportService(notices, new QuestionRepository(db), topics, questions, jobs, storage, extractor, ai, db);
        return (service, storage, extractor, ai, topics, questions, jobs);
    }

    private static ExamPdfFileUpload FakePdfUpload(string fileName, string marker = "exam-bytes")
    {
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4\n%" + marker + "\n");
        return new ExamPdfFileUpload(fileName, bytes.Length, new MemoryStream(bytes));
    }

    [Fact]
    public async Task EnqueueValidatesInputsFilesOwnershipAnswerKeyAndRollsBackStorageOnFailure()
    {
        var contest = await CreateContest("alice");
        var otherContest = await CreateContest("alice", "Outro Concurso");
        var bobContest = await CreateContest("bob", "Concurso Bob");
        var (service, storage, extractor, ai, topics, _, jobs) = CreateSuite();
        var topic = await topics.Create("alice", new("Direito Constitucional", null, contest.Id), default);
        var otherTopic = await topics.Create("alice", new("Português", null, otherContest.Id), default);

        const string validExamText = "VUNESP\nGuarda Civil Municipal\nQuestão 01. Sobre os direitos fundamentais previstos na Constituição Federal, assinale a alternativa correta.\nA) Opção A\nB) Opção B\nC) Opção C\nD) Opção D";
        const string validAnswerText = "GABARITO OFICIAL\n01 - C\n02 - B";
        extractor.Map("exam-1", [new(1, validExamText)]);
        extractor.Map("answer-1", [new(1, validAnswerText)]);
        extractor.Map("scanned", [new(1, "   ")]);
        extractor.Map("prose-no-key", [new(1, "1. A Constituição Federal de 1988 estabelece garantias fundamentais.\n2) É correto afirmar que a lei não excluirá da apreciação do Poder Judiciário lesão ou ameaça a direito.")]);

        // 503 when AI is not configured
        ai.Configured = false;
        var noAi = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "Guarda Civil Municipal", 2025, null, true,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("gabarito.pdf", "answer-1")), default));
        Assert.Equal(503, noAi.Status);
        ai.Configured = true;

        // 400 when OfficialAnswerConfirmed == false
        var unconfirmed = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "Guarda Civil Municipal", 2025, null, false,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("gabarito.pdf", "answer-1")), default));
        Assert.Equal(400, unconfirmed.Status);

        // 400 for non-PDF extension, invalid magic bytes, and > 15MB
        var wrongExt = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.txt", "exam-1"), null), default));
        Assert.Equal(400, wrongExt.Status);

        var badHeader = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            new("prova.pdf", 20, new MemoryStream(Encoding.UTF8.GetBytes("NOT-A-PDF-HEADER-123"))), null), default));
        Assert.Equal(400, badHeader.Status);

        var tooLarge = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            new("prova.pdf", 16 * 1024 * 1024, new MemoryStream("%PDF-1.4"u8.ToArray())), null), default));
        Assert.Equal(400, tooLarge.Status);

        // 400 when ExamFile and AnswerKeyFile are identical (same SHA-256)
        var identical = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("copia.pdf", "exam-1")), default));
        Assert.Equal(400, identical.Status);

        // 422 when PDF has no extractable text (OCR notice)
        var scanned = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.pdf", "scanned"), FakePdfUpload("gabarito.pdf", "answer-1")), default));
        Assert.Equal(422, scanned.Status);
        Assert.Contains("OCR", scanned.Message, StringComparison.OrdinalIgnoreCase);

        // Review Focus #1: 422 when single PDF has numbered prose ("1. A...", "2) É...") without GABARIT section
        var noKeySection = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.pdf", "prose-no-key"), null), default));
        Assert.Equal(422, noKeySection.Status);

        // 422 when separate AnswerKeyFile contains only prose without an answer key
        var proseAnswer = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("gabarito.pdf", "prose-no-key")), default));
        Assert.Equal(422, proseAnswer.Status);

        // 404 for another user's contest; 400 for topic belonging to another contest
        var foreignContest = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            bobContest.Id, null, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("gabarito.pdf", "answer-1")), default));
        Assert.Equal(404, foreignContest.Status);

        var wrongTopic = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, otherTopic.Id, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("gabarito.pdf", "answer-1")), default));
        Assert.Equal(400, wrongTopic.Status);

        // 409 for auto-classification when contest has 0 topics
        var emptyContest = await CreateContest("alice", "Concurso Sem Temas");
        var noTopics = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            emptyContest.Id, null, "VUNESP", "Prova 2025", "", 2025, null, true,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("gabarito.pdf", "answer-1")), default));
        Assert.Equal(409, noTopics.Status);

        Assert.Empty(storage.Files);

        // Review Focus #3: 429 on Enqueue deletes saved temporary PDFs immediately
        for (var i = 0; i < 3; i++)
            await jobs.Enqueue("alice", JobKind.GenerateQuestions, new { i }, default, contest.Id);
        var tooMany = await Assert.ThrowsAsync<AppException>(() => service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova 2025", "Guarda Civil Municipal", 2025, null, true,
            FakePdfUpload("prova.pdf", "exam-1"), FakePdfUpload("gabarito.pdf", "answer-1")), default));
        Assert.Equal(429, tooMany.Status);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task ProcessImportsVerifiedQuestionsSeparatesDuplicatesRejectionsAndCleansUpFilesAfterCommit()
    {
        var contest = await CreateContest("alice");
        var (service, storage, extractor, ai, topics, questions, _) = CreateSuite();
        var tConst = await topics.Create("alice", new("Direito Constitucional", null, contest.Id), default);
        var tPort = await topics.Create("alice", new("Língua Portuguesa", null, contest.Id), default);

        // Pre-existing identical question (duplicate) and conflicting question (different answer key)
        const string dupStmt = "Sobre os princípios da Administração Pública na Constituição Federal, assinale a correta.";
        const string conflictStmt = "Assinale a alternativa que apresenta uso correto do acento indicativo de crase.";
        await questions.Save("alice", dupStmt, ["Legalidade e impessoalidade", "Apenas eficiência", "Apenas sigilo", "Nenhum princípio"], 0,
            [tConst.Id], QuestionOrigin.PreviousExam, "VUNESP", "Prova 2025", "Guarda Civil Municipal", 2025,
            null, "antigo.pdf, questão 1", null, null, default, contest.Id);
        await questions.Save("alice", conflictStmt, ["Fui à praia ontem", "Fui a pé cedo", "Entreguei a ele", "Voltei a casa"], 1,
            [tPort.Id], QuestionOrigin.PreviousExam, "VUNESP", "Prova 2025", "Guarda Civil Municipal", 2025,
            null, "antigo.pdf, questão 2", null, null, default, contest.Id);

        const string validStmt = "De acordo com a Constituição Federal, a casa é asilo inviolável do indivíduo, salvo em caso de flagrante delito.";
        const string examText =
            "VUNESP - GUARDA CIVIL MUNICIPAL\n" +
            "01. " + dupStmt + "\nA) Legalidade e impessoalidade\nB) Apenas eficiência\nC) Apenas sigilo\nD) Nenhum princípio\n" +
            "02. " + conflictStmt + "\nA) Fui à praia ontem\nB) Fui a pé cedo\nC) Entreguei a ele\nD) Voltei a casa\n" +
            "03. " + validStmt + "\nA) A afirmação está integralmente correta\nB) Permite entrada livre à noite\nC) Exclui determinação judicial\nD) Veda socorro em desastre\n" +
            "04. Sobre a concordância verbal na frase apresentada, escolha a opção adequada.\nA) Houve muitos casos\nB) Houveram muitos casos\nC) Fazem dez anos\nD) Existe problemas\n" +
            "05. Questão anulada oficialmente pela banca examinadora.\nA) Opção um\nB) Opção dois\nC) Opção três\nD) Opção quatro\n";
        const string answerText = """
            GABARITO OFICIAL
            001 - Guarda Civil Municipal
            01 - A
            02 - A
            03 - A
            04 - A
            05 - ANULADA
            002 - Agente Administrativo
            01 - D
            02 - D
            03 - D
            04 - D
            05 - B
            """;

        extractor.Map("exam-full", [new(1, examText)]);
        extractor.Map("key-full", [new(1, answerText)]);

        ai.Enqueue(new ExtractedPdfExamBatch([
            // Q1: exact duplicate already in DB
            new(1, dupStmt, ["Legalidade e impessoalidade", "Apenas eficiência", "Apenas sigilo", "Nenhum princípio"], 0,
                "Guarda Civil Municipal", "001 - Guarda Civil Municipal", 2025, [tConst.Id.ToString()], "princípios da Administração Pública"),
            // Q2: conflicts with pre-existing question (answer 0 vs existing 1) -> conflict_existing
            new(2, conflictStmt, ["Fui à praia ontem", "Fui a pé cedo", "Entreguei a ele", "Voltei a casa"], 0,
                "Guarda Civil Municipal", "001 - Guarda Civil Municipal", 2025, [tPort.Id.ToString()], "acento indicativo de crase"),
            // Q3: valid new question -> imported!
            new(3, validStmt, ["A afirmação está integralmente correta", "Permite entrada livre à noite", "Exclui determinação judicial", "Veda socorro em desastre"], 0,
                "Guarda Civil Municipal", "001 - Guarda Civil Municipal", 2025, [tConst.Id.ToString()], "casa é asilo inviolável"),
            // Q4: valid statement & answer, but topicEvidence is fabricated -> no_matching_topic
            new(4, "Sobre a concordância verbal na frase apresentada, escolha a opção adequada.",
                ["Houve muitos casos", "Houveram muitos casos", "Fazem dez anos", "Existe problemas"], 0,
                "Guarda Civil Municipal", "001 - Guarda Civil Municipal", 2025, [tPort.Id.ToString()], "evidência inventada fora do texto"),
            // Q5: annulled in official answer key -> answer_key_mismatch
            new(5, "Questão anulada oficialmente pela banca examinadora.",
                ["Opção um", "Opção dois", "Opção três", "Opção quatro"], 0,
                "Guarda Civil Municipal", "001 - Guarda Civil Municipal", 2025, [tConst.Id.ToString()], "Questão anulada oficialmente"),
            // Q6: fabricated statement not in PDF -> statement_not_in_pdf
            new(6, "Enunciado totalmente inventado pela IA que não existe no PDF da prova.",
                ["Fake A", "Fake B", "Fake C", "Fake D"], 0,
                "Guarda Civil Municipal", "001 - Guarda Civil Municipal", 2025, [tConst.Id.ToString()], "Enunciado totalmente inventado"),
        ]));

        var enqueued = await service.Enqueue("alice", new(
            contest.Id, null, "VUNESP", "Prova GCM 2025", "Guarda Civil Municipal", 2025, null, true,
            FakePdfUpload("prova-gcm.pdf", "exam-full"), FakePdfUpload("gabarito-gcm.pdf", "key-full")), default);
        Assert.Equal(JobKind.ImportExamPdf, enqueued.Kind);
        Assert.Equal(2, storage.Files.Count);

        var job = await db.Jobs.SingleAsync(j => j.Id == enqueued.Id);
        await service.Process(job, default);

        // Partial because 1 imported and 4 rejected; duplicates counted separately (1); temp files cleaned up post-commit!
        Assert.Equal(JobStatus.Partial, job.Status);
        Assert.Empty(storage.Files);

        using var resultDoc = JsonDocument.Parse(job.Result!);
        var root = resultDoc.RootElement;
        Assert.Equal(1, root.GetProperty("imported").GetInt32());
        Assert.Equal(1, root.GetProperty("duplicates").GetInt32());
        Assert.Equal(4, root.GetProperty("rejected").GetInt32());
        var codes = root.GetProperty("rejectionReasons").EnumerateArray().Select(r => r.GetProperty("code").GetString()).ToHashSet();
        Assert.Contains("conflict_existing", codes);
        Assert.Contains("no_matching_topic", codes);
        Assert.Contains("answer_key_mismatch", codes);
        Assert.Contains("statement_not_in_pdf", codes);

        var savedQuestions = await db.Questions.Include(q => q.Topics).Where(q => q.ContestId == contest.Id).ToListAsync();
        Assert.Equal(3, savedQuestions.Count); // 2 pre-existing + 1 new
        var importedQ = Assert.Single(savedQuestions, q => q.Statement == validStmt);
        Assert.Equal(QuestionOrigin.PreviousExam, importedQ.Origin);
        Assert.Null(importedQ.SourceUrl);
        Assert.Contains("Guarda Civil Municipal", importedQ.SourceReference);
        Assert.Contains("questão 3", importedQ.SourceReference);
        Assert.Contains("prova-gcm.pdf", importedQ.SourceReference);
        Assert.Single(importedQ.Topics, t => t.TopicId == tConst.Id);
    }

    [Fact]
    public async Task ProcessSupportsSinglePdfWithNumberedProseAndTrailingAnswerKeyAndFixedTopic()
    {
        // Review Focus #1: Single PDF with "1. A Constituição..." and "2) É correto..." + GABARITO on page 2
        var contest = await CreateContest("alice");
        var (service, storage, extractor, ai, topics, _, _) = CreateSuite();
        var topic = await topics.Create("alice", new("Direito Constitucional", null, contest.Id), default);

        const string page1 = """
            PROVA OBJETIVA - ANALISTA
            O gabarito oficial será divulgado em até 48 horas no portal da banca.
            1. A Constituição Federal de 1988 assegura a liberdade de manifestação do pensamento, vedado o anonimato.
            A) Afirmação correta conforme o art. 5º
            B) Permite o anonimato irrestrito
            C) Proíbe a manifestação de pensamento
            D) Aplica-se somente a servidores
            2) É correto afirmar que todos são iguais perante a lei, sem distinção de qualquer natureza.
            A) Apenas natos
            B) Princípio da isonomia constitucional
            C) Apenas maiores de 21 anos
            D) Exceto residentes estrangeiros
            """;
        const string page2 = """
            GABARITO OFICIAL
            1 2
            A B
            """;
        extractor.Map("single-pdf", [new(1, page1), new(2, page2)]);

        ai.Enqueue(new ExtractedPdfExamBatch([
            new(1, "A Constituição Federal de 1988 assegura a liberdade de manifestação do pensamento, vedado o anonimato.",
                ["Afirmação correta conforme o art. 5º", "Permite o anonimato irrestrito", "Proíbe a manifestação de pensamento", "Aplica-se somente a servidores"],
                0, "Analista", "", 2025, [], ""),
            new(2, "É correto afirmar que todos são iguais perante a lei, sem distinção de qualquer natureza.",
                ["Apenas natos", "Princípio da isonomia constitucional", "Apenas maiores de 21 anos", "Exceto residentes estrangeiros"],
                1, "Analista", "", 2025, [], ""),
        ]));

        var enqueued = await service.Enqueue("alice", new(
            contest.Id, topic.Id, "VUNESP", "Prova Única 2025", "Analista", 2025, "https://www.vunesp.com.br/prova.pdf", true,
            FakePdfUpload("prova-com-gabarito.pdf", "single-pdf"), null), default);

        var job = await db.Jobs.SingleAsync(j => j.Id == enqueued.Id);
        await service.Process(job, default);

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Empty(storage.Files);
        using var resultDoc = JsonDocument.Parse(job.Result!);
        Assert.Equal(2, resultDoc.RootElement.GetProperty("imported").GetInt32());
        Assert.Equal(0, resultDoc.RootElement.GetProperty("rejected").GetInt32());
        Assert.Equal(2, await db.Questions.CountAsync(q => q.ContestId == contest.Id));
    }

    [Fact]
    public async Task ProcessHandlesMultiChunkOverlapCheckpointResumeAndPreservesFilesOnFailure()
    {
        // Review Focus #3: Multi-chunk overlap deduplicates boundary question; transient AI failure preserves temp files and resumes from checkpoint
        var contest = await CreateContest("alice");
        var (service, storage, extractor, ai, topics, _, jobs) = CreateSuite();
        var topic = await topics.Create("alice", new("Direito Administrativo", null, contest.Id), default);

        const string q1Stmt = "Questão 1 do bloco um sobre atos administrativos e sua presunção de legitimidade.";
        const string q2Stmt = "Questão 2 na fronteira entre blocos sobre licitações públicas e dispensa.";
        const string q3Stmt = "Questão 3 do bloco dois sobre improbidade administrativa e responsabilidade.";
        var pad = new string('X', 5000);
        var page1 = $"PROVA ADMINISTRATIVO\n01. {q1Stmt}\nA) Legitimidade A\nB) Legitimidade B\n{pad}";
        var page2 = $"02. {q2Stmt}\nA) Dispensa A\nB) Dispensa B\n{pad}";
        var page3 = $"03. {q3Stmt}\nA) Improbidade A\nB) Improbidade B";
        const string key = "GABARITO OFICIAL\n1 A\n2 B\n3 A";

        extractor.Map("multi-exam", [new(1, page1), new(2, page2), new(3, page3)]);
        extractor.Map("multi-key", [new(1, key)]);

        // Chunk 1 succeeds with Q1 & Q2; Chunk 2 fails with transient AI exception!
        ai.Enqueue(new ExtractedPdfExamBatch([
            new(1, q1Stmt, ["Legitimidade A", "Legitimidade B"], 0, "Analista", "", 2025, [], ""),
            new(2, q2Stmt, ["Dispensa A", "Dispensa B"], 1, "Analista", "", 2025, [], ""),
        ]));
        ai.EnqueueError(new AppException(502, "Tempo esgotado no provedor de IA."));

        var enqueued = await service.Enqueue("alice", new(
            contest.Id, topic.Id, "FGV", "Prova Multi", "Analista", 2025, null, true,
            FakePdfUpload("multi.pdf", "multi-exam"), FakePdfUpload("multi-gab.pdf", "multi-key")), default);

        var job = await db.Jobs.SingleAsync(j => j.Id == enqueued.Id);
        job.Status = JobStatus.Processing;
        job.Attempts = 1;
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<AppException>(() => service.Process(job, default));

        // Simulate JobWorker marking Failed -> temp files MUST remain intact!
        job.Status = JobStatus.Failed;
        job.Error = "Tempo esgotado no provedor de IA.";
        await db.SaveChangesAsync();
        Assert.Equal(2, storage.Files.Count);
        Assert.Equal(2, await db.Questions.CountAsync(q => q.ContestId == contest.Id));
        Assert.Equal(2, ai.Calls);

        // Retry resumes from chunk 2 (never re-runs chunk 1) and ignores overlapping Q2 while importing Q3
        await jobs.Retry("alice", job.Id, default);
        job = await db.Jobs.SingleAsync(j => j.Id == enqueued.Id);
        job.Status = JobStatus.Processing;
        job.Attempts = 2;
        await db.SaveChangesAsync();

        ai.Enqueue(new ExtractedPdfExamBatch([
            new(2, q2Stmt, ["Dispensa A", "Dispensa B"], 1, "Analista", "", 2025, [], ""), // overlap duplicate
            new(3, q3Stmt, ["Improbidade A", "Improbidade B"], 0, "Analista", "", 2025, [], ""),
        ]));
        ai.Enqueue(new ExtractedPdfExamBatch([])); // in case a 3rd chunk exists

        await service.Process(job, default);

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Empty(storage.Files); // Cleaned up now that terminal Completed committed!
        Assert.Equal(3, await db.Questions.CountAsync(q => q.ContestId == contest.Id));
        using var resultDoc = JsonDocument.Parse(job.Result!);
        Assert.Equal(3, resultDoc.RootElement.GetProperty("imported").GetInt32());
        Assert.Equal(0, resultDoc.RootElement.GetProperty("rejected").GetInt32());
    }

    [Fact]
    public void SelectAnswerKeyPromptTextSlicesAroundRequestedRoleForLargeMultiCargoVunespKeys()
    {
        // Review Focus #2: Multi-cargo VUNESP answer key > 45,000 chars slices the target cargo window
        var sb = new StringBuilder();
        sb.AppendLine("GABARITO OFICIAL - CONCURSO PREFEITURA");
        for (var c = 1; c <= 120; c++)
        {
            sb.AppendLine($"{c:000} - Cargo Genérico Número {c}");
            for (var q = 1; q <= 40; q++) sb.Append($"{q:00} - A ");
            sb.AppendLine();
        }
        sb.AppendLine("121 - Guarda Civil Municipal");
        sb.AppendLine("01 - C 02 - B 03 - D 04 - A");
        for (var c = 122; c <= 160; c++)
        {
            sb.AppendLine($"{c:000} - Outro Cargo Posterior {c}");
            for (var q = 1; q <= 40; q++) sb.Append($"{q:00} - B ");
            sb.AppendLine();
        }
        var fullKey = sb.ToString();
        Assert.True(fullKey.Length > 45_000);

        var sliced = ExamPdfImportService.SelectAnswerKeyPromptText(fullKey, "Guarda Civil Municipal", 45_000);
        Assert.True(sliced.Length <= 45_000);
        Assert.Contains("121 - Guarda Civil Municipal", sliced);
        Assert.Contains("01 - C 02 - B 03 - D 04 - A", sliced);
    }

    [Fact]
    public async Task ExtractAnswerKeySectionHandlesRepeatedHeadersAndRealPdfPigExtraction()
    {
        var pdfBytes = CreateMinimalPdf(
            "PROVA OBJETIVA VUNESP\nO gabarito oficial sera divulgado em breve.\n01. Sobre principios constitucionais da administracao publica.\nA) Legalidade\nB) Sigilo",
            "GABARITO OFICIAL\n001 - Cargo A\n01 - A\n02 - B",
            "GABARITO OFICIAL\n002 - Cargo B\n01 - C\n02 - D");
        var pages = await new PdfPigTextExtractor().ExtractAsync(new MemoryStream(pdfBytes), default);
        Assert.Equal(3, pages.Count);

        var section = ExamPdfImportService.ExtractAnswerKeySection(pages);
        Assert.Single(section.ExamPages);
        Assert.Contains("001 - Cargo A", section.AnswerText);
        Assert.Contains("002 - Cargo B", section.AnswerText);

        var normExam = StudyRules.Normalize("Texto base da questao numero um da prova.\nRodape pagina 1\nAssinale a alternativa correta sobre o tema.\nOpcao A\nOpcao B");
        Assert.True(ExamPdfImportService.StatementMatchesPdf(
            "Texto base da questao numero um da prova.\nAssinale a alternativa correta sobre o tema.",
            ["Opcao A", "Opcao B"], normExam));
        Assert.False(ExamPdfImportService.StatementMatchesPdf(
            "Texto base da questao numero um da prova.\nFake 1\nFake 2\nFake 3\nFake 4\nFake 5\nFake 6",
            ["Opcao A", "Opcao B"], normExam));
    }

    [Fact]
    public void ExtractAnswerKeySectionHandlesPostRecursoRepeatedBannersAndSamePageSubHeadings()
    {
        // Important #1a: Cover mentions "gabarito" + "interposição de recursos", answer key titled "PÓS-RECURSO",
        // and page 4 repeats a contest banner above its repeated "GABARITO DEFINITIVO - PÓS-RECURSO" heading.
        IReadOnlyList<PdfPageText> multiPagePages =
        [
            new(1, "INSTRUÇÕES\nMarque suas respostas no gabarito oficial.\nO prazo para interposição de recursos é de 2 dias."),
            new(2, "01. Sobre os direitos fundamentais previstos na Constituição Federal, assinale a correta.\nA) Opção A\nB) Opção B"),
            new(3, "PREFEITURA MUNICIPAL DE CAMPINAS\nGABARITO DEFINITIVO - PÓS-RECURSO\n001 - Cargo A\n01 - A\n02 - B"),
            new(4, "PREFEITURA MUNICIPAL DE CAMPINAS\nCONCURSO PÚBLICO 2025\nGABARITO DEFINITIVO - PÓS-RECURSO\n002 - Cargo B\n01 - C\n02 - D")
        ];
        var multiSection = ExamPdfImportService.ExtractAnswerKeySection(multiPagePages);
        Assert.Equal(2, multiSection.ExamPages.Count);
        Assert.Contains("001 - Cargo A", multiSection.AnswerText);
        Assert.Contains("002 - Cargo B", multiSection.AnswerText);
        Assert.DoesNotContain("Marque suas respostas", multiSection.AnswerText);

        // Important #1b: Same-page repeated sub-headings keep ALL sub-blocks in AnswerText
        IReadOnlyList<PdfPageText> samePageSubHeadings =
        [
            new(1, "01. Enunciado real da prova com mais de quarenta caracteres.\nA) Opção A\nB) Opção B"),
            new(2, "GABARITO - CONHECIMENTOS GERAIS\n01 - A\n02 - B\nGABARITO - CONHECIMENTOS ESPECÍFICOS\n03 - C\n04 - D")
        ];
        var subSection = ExamPdfImportService.ExtractAnswerKeySection(samePageSubHeadings);
        Assert.Single(subSection.ExamPages);
        Assert.Contains("01 - A", subSection.AnswerText);
        Assert.Contains("04 - D", subSection.AnswerText);
    }

    [Fact]
    public void SelectAnswerKeyPromptTextHandlesCrLfAndPrioritizesCargoHeadingOverCoverMention()
    {
        // Important #2: \r\n line endings + cover line listing the role before >45k chars of other cargos
        var sb = new StringBuilder();
        sb.Append("GABARITO OFICIAL\r\n");
        sb.Append("Cargos contemplados: Agente Administrativo, Guarda Civil Municipal, Técnico.\r\n");
        for (var c = 1; c <= 200; c++)
        {
            sb.Append($"{c:000} - Cargo Genérico Número {c}\r\n");
            for (var q = 1; q <= 40; q++) sb.Append($"{q:00} - A ");
            sb.Append("\r\n");
        }
        sb.Append("201 - Guarda Civil Municipal\r\n");
        sb.Append("01 - C 02 - B 03 - D 04 - A\r\n");
        for (var c = 202; c <= 230; c++)
        {
            sb.Append($"{c:000} - Outro Cargo Posterior {c}\r\n");
            for (var q = 1; q <= 40; q++) sb.Append($"{q:00} - B ");
            sb.Append("\r\n");
        }
        var fullKey = sb.ToString();
        Assert.True(fullKey.Length > 60_000);

        var sliced = ExamPdfImportService.SelectAnswerKeyPromptText(fullKey, "Guarda Civil Municipal", 45_000);
        Assert.True(sliced.Length <= 45_000);
        Assert.Contains("201 - Guarda Civil Municipal", sliced);
        Assert.Contains("01 - C 02 - B 03 - D 04 - A", sliced);
    }

    [Fact]
    public void BuildPageChunksCoversLongExamsWithoutSilentlyDroppingTrailingPages()
    {
        // Important #3: 45 pages x 4,200 chars (~189k chars, valid under PdfPig 200k limit) must NOT drop trailing pages
        var pages = Enumerable.Range(1, 45)
            .Select(p => new PdfPageText(p, $"Questão {p:00}. " + new string('A', 4180) + $" FIM_PAGINA_{p:00}"))
            .ToArray();
        var defaultResult = ExamPdfImportService.BuildPageChunksWithMetadata(pages);
        Assert.False(defaultResult.Truncated);
        Assert.Equal(0, defaultResult.DroppedSegments);
        Assert.Contains("FIM_PAGINA_45", defaultResult.Chunks[^1]);

        // Explicit tight maxChunks signals Truncated instead of silently discarding pages
        var tightResult = ExamPdfImportService.BuildPageChunksWithMetadata(pages.Take(5).ToArray(), maxChunks: 2);
        Assert.True(tightResult.Truncated);
        Assert.True(tightResult.DroppedSegments > 0);
    }

    [Fact]
    public async Task HttpImportPdfValidatesMultipartCsrfOwnershipAndEnqueuesJob()
    {
        var memStorage = new MemoryFileStorage();
        var fakeAi = new FakeAiClient { Configured = true };
        using var app = new ApiTestApplication();
        using var factory = app.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
            s.RemoveAll<INoticeFileStorage>();
            s.AddSingleton<INoticeFileStorage>(memStorage);
            s.RemoveAll<IAiClient>();
            s.AddSingleton<IAiClient>(fakeAi);
        }));
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var alice = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var bob = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();

        await Register(alice, "alice-pdf@example.invalid");
        await Register(bob, "bob-pdf@example.invalid");

        Guid contestId, topicId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var aliceId = await context.Users.Where(u => u.Email == "alice-pdf@example.invalid").Select(u => u.Id).SingleAsync();
            var notice = new ExamNotice
            {
                UserId = aliceId, Title = "Concurso PDF HTTP", FileName = "edital.pdf",
                StorageName = "http1.pdf", Sha256 = new string('e', 64), Role = "Analista", Board = "VUNESP"
            };
            context.Notices.Add(notice);
            await context.SaveChangesAsync();
            contestId = notice.Id;
            var topicService = new TopicService(new TopicRepository(context), context, new NoticeRepository(context));
            topicId = (await topicService.Create(aliceId, new("Direito Constitucional", null, contestId), default)).Id;
        }

        var examPdf = CreateMinimalPdf(
            "VUNESP - ANALISTA\n01. Sobre os principios fundamentais previstos na Constituicao Federal de 1988, assinale a correta.\nA) Republica federativa\nB) Monarquia parlamentar");
        var answerPdf = CreateMinimalPdf("GABARITO OFICIAL\n01 - A\n02 - B");
        var emptyPdf = CreateMinimalPdf("   ");

        MultipartFormDataContent BuildForm(Guid targetContestId, byte[] examBytes, byte[]? keyBytes = null)
        {
            var form = new MultipartFormDataContent();
            var examContent = new ByteArrayContent(examBytes);
            examContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(examContent, "examFile", "prova.pdf");
            if (keyBytes is not null)
            {
                var keyContent = new ByteArrayContent(keyBytes);
                keyContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                form.Add(keyContent, "answerKeyFile", "gabarito.pdf");
            }
            form.Add(new StringContent(targetContestId.ToString()), "contestId");
            form.Add(new StringContent(topicId.ToString()), "topicId");
            form.Add(new StringContent("VUNESP"), "board");
            form.Add(new StringContent("Prova Oficial 2025"), "exam");
            form.Add(new StringContent("Analista"), "role");
            form.Add(new StringContent("2025"), "year");
            form.Add(new StringContent("true"), "officialAnswerConfirmed");
            return form;
        }

        // 401 when anonymous
        using (var form = BuildForm(contestId, examPdf, answerPdf))
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/questions/import-pdf", form)).StatusCode);

        // 400 when CSRF header is missing
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        using (var form = BuildForm(contestId, examPdf, answerPdf))
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync("/api/questions/import-pdf", form)).StatusCode);

        // 404 when Bob tries to import into Alice's contest
        using (var form = BuildForm(contestId, examPdf, answerPdf))
            Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync("/api/questions/import-pdf", form)).StatusCode);

        // Restore CSRF for Alice; 422 for PDF without extractable text
        await Csrf(alice);
        using (var form = BuildForm(contestId, emptyPdf, answerPdf))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await alice.PostAsync("/api/questions/import-pdf", form)).StatusCode);

        // 202 Accepted for valid multipart upload
        using (var form = BuildForm(contestId, examPdf, answerPdf))
        {
            var response = await alice.PostAsync("/api/questions/import-pdf", form);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("ImportExamPdf", body.GetProperty("kind").GetString());
            Assert.Equal("Queued", body.GetProperty("status").GetString());
            Assert.Equal(2, memStorage.Files.Count);
        }
    }

    private static byte[] CreateMinimalPdf(params string[] pageLines)
    {
        var ms = new MemoryStream();
        void WriteAscii(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        var offsets = new List<long>();
        WriteAscii("%PDF-1.4\n");
        offsets.Add(ms.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        var pageObjIds = Enumerable.Range(0, pageLines.Length).Select(i => 4 + i * 2).ToArray();
        offsets.Add(ms.Position);
        WriteAscii($"2 0 obj\n<< /Type /Pages /Kids [{string.Join(' ', pageObjIds.Select(id => $"{id} 0 R"))}] /Count {pageLines.Length} >>\nendobj\n");
        offsets.Add(ms.Position);
        WriteAscii("3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");
        for (var i = 0; i < pageLines.Length; i++)
        {
            var pageId = 4 + i * 2;
            var contentId = pageId + 1;
            offsets.Add(ms.Position);
            WriteAscii($"{pageId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>\nendobj\n");
            var lines = pageLines[i].Replace("\r", "").Split('\n');
            var streamSb = new StringBuilder();
            streamSb.Append("BT\n/F1 12 Tf\n");
            var y = 740;
            foreach (var line in lines)
            {
                var escaped = line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
                streamSb.Append($"1 0 0 1 50 {y} Tm ({escaped}) Tj\n");
                y -= 16;
            }
            streamSb.Append("ET\n");
            var streamBytes = Encoding.Latin1.GetBytes(streamSb.ToString());
            offsets.Add(ms.Position);
            WriteAscii($"{contentId} 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n");
            ms.Write(streamBytes);
            WriteAscii("\nendstream\nendobj\n");
        }
        var xrefPos = ms.Position;
        WriteAscii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var off in offsets) WriteAscii($"{off:0000000000} 00000 n \n");
        WriteAscii($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return ms.ToArray();
    }

    private static async Task Csrf(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        var cookie = response.Headers.GetValues("Set-Cookie").Single(v => v.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
        var value = cookie["XSRF-TOKEN=".Length..].Split(';')[0];
        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(value));
    }

    private static async Task Register(HttpClient client, string email)
    {
        await Csrf(client);
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Pessoa de teste",
            email,
            password = "TesteLocal2026"
        });
        response.EnsureSuccessStatusCode();
        await Csrf(client);
    }

    private sealed class MemoryFileStorage : INoticeFileStorage
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
        public Task SaveAsync(string storageName, ReadOnlyMemory<byte> contents, CancellationToken ct)
        {
            Files[storageName] = contents.ToArray();
            return Task.CompletedTask;
        }
        public Task<Stream> OpenReadAsync(string storageName, CancellationToken ct) =>
            Task.FromResult<Stream>(new MemoryStream(Files[storageName]));
        public Task DeleteAsync(string storageName, CancellationToken ct)
        {
            Files.Remove(storageName);
            return Task.CompletedTask;
        }
    }

    private sealed class FakePdfExtractor : IPdfTextExtractor
    {
        private readonly Dictionary<string, IReadOnlyList<PdfPageText>> map = new(StringComparer.Ordinal);
        public void Map(string marker, IReadOnlyList<PdfPageText> pages) => map[marker] = pages;
        public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream content, CancellationToken ct)
        {
            using var reader = new StreamReader(content, Encoding.UTF8, leaveOpen: true);
            var raw = reader.ReadToEnd();
            foreach (var (marker, pages) in map)
                if (raw.Contains("%" + marker, StringComparison.Ordinal))
                    return Task.FromResult(pages);
            return Task.FromResult<IReadOnlyList<PdfPageText>>([]);
        }
    }

    private sealed class FakeAiClient : IAiClient
    {
        private readonly Queue<object> queue = new();
        public bool Configured { get; set; } = true;
        public string Model => "gpt-test";
        public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public int Calls { get; private set; }
        public void Enqueue(object value) => queue.Enqueue(value);
        public void EnqueueError(Exception ex) => queue.Enqueue(ex);
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false,
            IReadOnlyCollection<string>? searchDomains = null)
        {
            Calls++;
            if (queue.Count == 0) throw new InvalidOperationException("No queued AI response.");
            var next = queue.Dequeue();
            if (next is Exception ex) throw ex;
            return Task.FromResult((T)next);
        }
    }
}
