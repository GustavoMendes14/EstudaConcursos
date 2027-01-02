using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class QuestionManagementTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;

    private TopicService CreateTopics() => new(new TopicRepository(db), db, new NoticeRepository(db));
    private QuestionService CreateQuestions() => new(new QuestionRepository(db), new TopicRepository(db), db, CreateTopics(), new NoticeRepository(db));
    private StudyService CreateStudy() => new(new StudyRepository(db), new QuestionRepository(db), CreateTopics(), db);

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

    private async Task<ExamNotice> CreateContest(string userId, string title)
    {
        var notice = new ExamNotice
        {
            UserId = userId,
            Title = title,
            FileName = "edital.pdf",
            StorageName = Guid.NewGuid().ToString("N"),
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            Role = "Analista",
            Board = "VUNESP"
        };
        db.Notices.Add(notice);
        await db.SaveChangesAsync();
        return notice;
    }

    private async Task<Question> SaveSample(
        string userId,
        Guid? contestId,
        Guid[] topicIds,
        QuestionOrigin origin,
        string statement,
        string board = "VUNESP",
        string exam = "Concurso Exemplo",
        string? sourceRef = null,
        string? rationale = "Explicação preparada de teste.") =>
        await CreateQuestions().Save(
            userId,
            statement,
            ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"],
            1,
            topicIds,
            origin,
            board,
            exam,
            "Analista",
            2026,
            origin == QuestionOrigin.PreviousExam ? "https://www.vunesp.com.br/prova-2026" : null,
            sourceRef ?? (origin == QuestionOrigin.PreviousExam ? "Caderno 1, Q12" : "prompt:questions-v5-batch-review"),
            origin == QuestionOrigin.AiGenerated ? "gpt-test" : null,
            rationale,
            default,
            contestId);

    [Fact]
    public async Task FilteredSearchHandlesAccentsCaseTopicExpansionStatusAndIgnoresAiPromptMarkers()
    {
        var contest = await CreateContest("alice", "Concurso Filtros");
        var otherContest = await CreateContest("bob", "Concurso Bob");
        var topics = CreateTopics();
        var parent = await topics.Create("alice", new("Direito Administrativo", null, contest.Id), default);
        var child = await topics.Create("alice", new("Licitações", parent.Id, contest.Id), default);
        var otherTopic = await topics.Create("alice", new("Português", null, contest.Id), default);

        var qAi = await SaveSample("alice", contest.Id, [child.Id], QuestionOrigin.AiGenerated,
            "Sobre Licitação pública e dispensa, assinale a alternativa correta.", board: "Fundação VUNESP", exam: "Prefeitura X");
        var qPrev = await SaveSample("alice", contest.Id, [otherTopic.Id], QuestionOrigin.PreviousExam,
            "Assinale a frase com crase obrigatória na norma culta.", board: "FGV", exam: "Tribunal Y", sourceRef: "Caderno Azul Q45");

        var service = CreateQuestions();
        // Report qAi so it enters "Em revisão" with 1 report
        await service.Report("alice", qAi.Id, new("Enunciado confuso na dispensa."), default);

        // Accent & case insensitive search ("licitacao" matches "Licitação")
        var byText = await service.List("alice", new(1, contest.Id, Query: "licitacao"), default);
        var onlyText = Assert.Single(byText.Items);
        Assert.Equal(qAi.Id, onlyText.Id);
        Assert.Equal(1, onlyText.Version);
        Assert.Equal(1, onlyText.ReportCount);
        Assert.False(onlyText.Available);

        // Review Focus #1: searching "prompt" or "batch-review" must NOT match AiGenerated internal SourceReference
        var promptSearch = await service.List("alice", new(1, contest.Id, Query: "batch-review"), default);
        Assert.Empty(promptSearch.Items);
        // Searching SourceReference on PreviousExam DOES match
        var refSearch = await service.List("alice", new(1, contest.Id, Query: "Caderno Azul"), default);
        Assert.Equal(qPrev.Id, Assert.Single(refSearch.Items).Id);

        // Topic expansion: parent topic returns question linked to child
        var byParent = await service.List("alice", new(1, contest.Id, TopicId: parent.Id), default);
        Assert.Equal(qAi.Id, Assert.Single(byParent.Items).Id);

        // Status, origin and board filters
        var inReview = await service.List("alice", new(1, contest.Id, Status: "review"), default);
        Assert.Equal(qAi.Id, Assert.Single(inReview.Items).Id);
        var available = await service.List("alice", new(1, contest.Id, Status: "available"), default);
        Assert.Equal(qPrev.Id, Assert.Single(available.Items).Id);
        var byBoard = await service.List("alice", new(1, contest.Id, Board: "vunesp"), default);
        Assert.Equal(qAi.Id, Assert.Single(byBoard.Items).Id);
        var byOrigin = await service.List("alice", new(1, contest.Id, Origin: QuestionOrigin.PreviousExam), default);
        Assert.Equal(qPrev.Id, Assert.Single(byOrigin.Items).Id);

        // Validation errors (400) and ownership isolation (404)
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => service.List("alice", new(1, contest.Id, Status: "invalid"), default))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => service.List("alice", new(1, contest.Id, Query: new string('a', 201)), default))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => service.List("alice", new(1, contest.Id, Board: new string('b', 151)), default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => service.List("alice", new(1, otherContest.Id), default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => service.List("bob", new(1, contest.Id, TopicId: parent.Id), default))).Status);
    }

    [Fact]
    public async Task SummaryCountsContestBreakdownAndBoardsAndListHidesAnswersOverHttp()
    {
        using var app = new ApiTestApplication();
        using var factory = app.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>())));
        using var alice = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var bob = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();

        await Register(alice, "alice-qm@example.invalid");
        await Register(bob, "bob-qm@example.invalid");

        Guid contestId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var aliceId = await context.Users.Where(u => u.Email == "alice-qm@example.invalid").Select(u => u.Id).SingleAsync();
            var notice = new ExamNotice
            {
                UserId = aliceId, Title = "Concurso Banco", FileName = "edital.pdf",
                StorageName = "qm1", Sha256 = new string('c', 64), Role = "Cargo", Board = "VUNESP"
            };
            context.Notices.Add(notice);
            await context.SaveChangesAsync();
            contestId = notice.Id;

            var topics = new TopicService(new TopicRepository(context), context, new NoticeRepository(context));
            var topic = await topics.Create(aliceId, new("Direito", null, contestId), default);
            var qs = new QuestionService(new QuestionRepository(context), new TopicRepository(context), context, topics, new NoticeRepository(context));
            var q1 = await qs.Save(aliceId, "Questão IA número um para resumo do banco.", ["A", "B", "C"], 1, [topic.Id],
                QuestionOrigin.AiGenerated, "VUNESP", "Concurso Banco", "", 2026, null, "prompt:test", "gpt-test", "Segredo explicação", default, contestId);
            await qs.Save(aliceId, "Questão anterior número dois para resumo do banco.", ["A", "B", "C"], 0, [topic.Id],
                QuestionOrigin.PreviousExam, "FGV", "Concurso Banco", "", 2025, "https://conhecimento.fgv.br/p1", "Q1", null, null, default, contestId);
            await qs.Report(aliceId, q1.Id, new("Precisa revisar texto."), default);
        }

        var summary = await Body(await alice.GetAsync($"/api/questions/summary?contestId={contestId}"));
        Assert.Equal(2, summary.GetProperty("total").GetInt32());
        Assert.Equal(1, summary.GetProperty("available").GetInt32());
        Assert.Equal(1, summary.GetProperty("inReview").GetInt32());
        Assert.Equal(1, summary.GetProperty("previousExam").GetInt32());
        Assert.Equal(1, summary.GetProperty("aiGenerated").GetInt32());
        var boards = summary.GetProperty("boards").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal(["FGV", "VUNESP"], boards);

        // Isolation: Bob gets 404 on Alice's contest summary
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/questions/summary?contestId={contestId}")).StatusCode);

        // List endpoint NEVER leaks correctAlternativeId or rationale
        var list = await Body(await alice.GetAsync($"/api/questions?page=1&contestId={contestId}&status=review"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var item = list.GetProperty("items")[0];
        Assert.False(item.TryGetProperty("correctAlternativeId", out _));
        Assert.False(item.TryGetProperty("rationale", out _));
        Assert.Equal(1, item.GetProperty("reportCount").GetInt32());
    }

    [Fact]
    public async Task GetDetailReturnsAlternativesAnswerRationaleAndNewestReportsFirstWithIsolation()
    {
        var contest = await CreateContest("alice", "Concurso Detalhe");
        var topic = await CreateTopics().Create("alice", new("Direito Penal", null, contest.Id), default);
        var q = await SaveSample("alice", contest.Id, [topic.Id], QuestionOrigin.AiGenerated,
            "Questão de Direito Penal para inspecionar detalhe completo.");
        var service = CreateQuestions();
        await service.Report("alice", q.Id, new("Primeiro relato antigo."), default);
        await db.Reports.Where(r => r.QuestionId == q.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.CreatedAt, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)));
        await service.Report("alice", q.Id, new("Segundo relato mais recente."), default);

        var detail = await service.Get("alice", q.Id, default);
        Assert.Equal(q.Id, detail.Id);
        Assert.Equal(1, detail.Version);
        Assert.False(detail.Available);
        Assert.Equal(1, detail.CorrectIndex);
        Assert.Equal(q.CorrectAlternativeId, detail.CorrectAlternativeId);
        Assert.Equal(4, detail.Alternatives.Count);
        Assert.Equal("Explicação preparada de teste.", detail.Rationale);
        Assert.Equal(2, detail.Reports.Count);
        Assert.Equal("Segundo relato mais recente.", detail.Reports[0].Reason);
        Assert.Equal("Primeiro relato antigo.", detail.Reports[1].Reason);

        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => service.Get("bob", q.Id, default))).Status);
    }

    [Fact]
    public async Task UpdateBumpsVersionOnContentChangeResizesAlternativesAndPreservesHistoricalSnapshots()
    {
        var contest = await CreateContest("alice", "Concurso Edição");
        var topics = CreateTopics();
        var t1 = await topics.Create("alice", new("Constitucional", null, contest.Id), default);
        var t2 = await topics.Create("alice", new("Administrativo", null, contest.Id), default);
        var q = await SaveSample("alice", contest.Id, [t1.Id], QuestionOrigin.AiGenerated,
            "Enunciado original antes da edição versionada.");

        // Answer in a session BEFORE editing
        var study = CreateStudy();
        var session = await study.Start("alice", new([t1.Id], null, 1, contest.Id), default);
        await study.Answer("alice", session.Id, session.Items[0].Id, q.CorrectAlternativeId, default);
        var snapshotBefore = session.Items[0].Snapshot;

        var service = CreateQuestions();
        // Metadata/availability-only edit does NOT bump version
        var metaOnly = await service.Update("alice", q.Id, new(
            q.Statement,
            ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"],
            1,
            [t1.Id, t2.Id],
            "FGV",
            "Novo Exame",
            "Novo Cargo",
            2026,
            "https://tentativa-nao-permitida.gov.br",
            "tentativa-sobrescrever-prompt",
            "Explicação preparada de teste.",
            false,
            false), default);
        Assert.Equal(1, metaOnly.Version);
        Assert.False(metaOnly.Available);
        Assert.Equal(2, metaOnly.TopicIds.Length);
        // Review Focus #3: AiGenerated preserves SourceUrl=null and SourceReference="prompt:questions-v5-batch-review"
        Assert.Null(metaOnly.SourceUrl);
        Assert.Equal("prompt:questions-v5-batch-review", metaOnly.SourceReference);

        // Review Focus #2: shrink alternatives 4 -> 3, change statement, correctIndex, and 20,000-char rationale -> bumps version to 2
        var longRationale = new string('x', 20000);
        var shrunk = await service.Update("alice", q.Id, new(
            "Enunciado atualizado versão dois com três alternativas.",
            ["Nova A", "Nova B", "Nova C"],
            2,
            [t2.Id],
            "FGV",
            "Novo Exame",
            "Novo Cargo",
            2026,
            null,
            null,
            longRationale,
            true,
            false), default);
        Assert.Equal(2, shrunk.Version);
        Assert.True(shrunk.Available);
        Assert.Equal(3, shrunk.Alternatives.Count);
        Assert.Equal(2, shrunk.CorrectIndex);
        Assert.Equal("Nova C", shrunk.Alternatives.Single(a => a.Id == shrunk.CorrectAlternativeId).Text);
        Assert.Equal(20000, shrunk.Rationale!.Length);

        // Grow alternatives 3 -> 5 -> bumps version to 3, no orphan alternatives in DB
        var grown = await service.Update("alice", q.Id, new(
            "Enunciado atualizado versão três com cinco alternativas.",
            ["Opt 1", "Opt 2", "Opt 3", "Opt 4", "Opt 5"],
            4,
            [t2.Id],
            "FGV",
            "Novo Exame",
            "Novo Cargo",
            2026,
            null,
            null,
            "Explicação revisada.",
            true,
            false), default);
        Assert.Equal(3, grown.Version);
        Assert.Equal(5, grown.Alternatives.Count);
        Assert.Equal(4, grown.CorrectIndex);
        Assert.Equal(5, await db.Set<Alternative>().CountAsync(a => a.QuestionId == q.Id));

        // 20,001-char rationale rejected
        var tooLong = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", q.Id, new(
            grown.Statement, ["Opt 1", "Opt 2", "Opt 3", "Opt 4", "Opt 5"], 4, [t2.Id],
            "FGV", "Novo Exame", "Novo Cargo", 2026, null, null, new string('y', 20001), true, false), default));
        Assert.Equal(400, tooLong.Status);

        // Historical session snapshot untouched!
        db.ChangeTracker.Clear();
        var reloadedSession = await study.Get("alice", session.Id, default);
        Assert.Equal(snapshotBefore, reloadedSession.Items[0].Snapshot);
    }

    [Fact]
    public async Task UpdateEnforcesPreviousExamConfirmationFingerprintUniquenessAndContestScope()
    {
        var c1 = await CreateContest("alice", "Concurso Um");
        var c2 = await CreateContest("alice", "Concurso Dois");
        var topics = CreateTopics();
        var t1 = await topics.Create("alice", new("Português", null, c1.Id), default);
        var t2 = await topics.Create("alice", new("Português", null, c2.Id), default);

        var qPrev = await SaveSample("alice", c1.Id, [t1.Id], QuestionOrigin.PreviousExam,
            "Questão oficial número um para validação de edição.");
        var qOther = await SaveSample("alice", c1.Id, [t1.Id], QuestionOrigin.PreviousExam,
            "Questão oficial número dois já cadastrada neste concurso.");
        var service = CreateQuestions();
        await service.Report("alice", qPrev.Id, new("Conferir gabarito oficial."), default);

        // Reactivating PreviousExam without OfficialAnswerConfirmed -> 400
        var unconfirmedReactivate = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", qPrev.Id, new(
            qPrev.Statement, ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 1,
            [t1.Id], "VUNESP", "Concurso Exemplo", "Analista", 2026,
            "https://www.vunesp.com.br/prova-2026", "Caderno 1, Q12", null, true, false), default));
        Assert.Equal(400, unconfirmedReactivate.Status);

        // Changing content of PreviousExam without OfficialAnswerConfirmed -> 400
        var unconfirmedContent = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", qPrev.Id, new(
            "Enunciado oficial corrigido após conferência.", ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 1,
            [t1.Id], "VUNESP", "Concurso Exemplo", "Analista", 2026,
            "https://www.vunesp.com.br/prova-2026", "Caderno 1, Q12", null, false, false), default));
        Assert.Equal(400, unconfirmedContent.Status);

        // Duplicate fingerprint against qOther -> 409
        var duplicate = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", qPrev.Id, new(
            qOther.Statement, ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 1,
            [t1.Id], "VUNESP", "Concurso Exemplo", "Analista", 2026,
            "https://www.vunesp.com.br/prova-2026", "Caderno 1, Q12", null, true, true), default));
        Assert.Equal(409, duplicate.Status);

        // Cross-contest topic -> 400
        var crossContest = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", qPrev.Id, new(
            qPrev.Statement, ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 1,
            [t2.Id], "VUNESP", "Concurso Exemplo", "Analista", 2026,
            "https://www.vunesp.com.br/prova-2026", "Caderno 1, Q12", null, true, true), default));
        Assert.Equal(400, crossContest.Status);

        // Valid confirmed edit & reactivation succeeds
        var updated = await service.Update("alice", qPrev.Id, new(
            "Enunciado oficial corrigido com confirmação.", ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 2,
            [t1.Id], "VUNESP", "Concurso Exemplo", "Analista", 2026,
            "https://www.vunesp.com.br/prova-2026", "Caderno 1, Q12", "Comentário opcional.", true, true), default);
        Assert.True(updated.Available);
        Assert.Equal(2, updated.Version);
        Assert.Equal(QuestionOrigin.PreviousExam, updated.Origin);

        // Existing PreviousExam that ALREADY had SourceUrl must keep requiring a valid HTTPS SourceUrl
        var clearedExistingUrl = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", qPrev.Id, new(
            updated.Statement, ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 2,
            [t1.Id], "VUNESP", "Concurso Exemplo", "Analista", 2026,
            null, "Caderno 1, Q12", "Comentário opcional.", true, true), default));
        Assert.Equal(400, clearedExistingUrl.Status);

        // Review Focus #4: PreviousExam imported from PDF with SourceUrl == null allows editing & reactivating with SourceUrl == null
        var qPdf = await service.Save("alice", "Questão importada de PDF sem URL oficial para teste do Bloco 2.",
            ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 1, [t1.Id],
            QuestionOrigin.PreviousExam, "VUNESP", "Concurso PDF", "Analista", 2025,
            null, "prova.pdf, questão 1", null, null, default, c1.Id);
        await service.Report("alice", qPdf.Id, new("Conferir enunciado importado de PDF."), default);

        // Still rejects invalid non-HTTPS URL when provided
        var invalidPdfUrl = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", qPdf.Id, new(
            qPdf.Statement, ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 1,
            [t1.Id], "VUNESP", "Concurso PDF", "Analista", 2025,
            "http://inseguro.example.com/prova.pdf", "prova.pdf, questão 1", null, true, true), default));
        Assert.Equal(400, invalidPdfUrl.Status);

        // Still requires OfficialAnswerConfirmed when editing/reactivating
        var unconfirmedPdf = await Assert.ThrowsAsync<AppException>(() => service.Update("alice", qPdf.Id, new(
            "Enunciado importado de PDF ajustado sem confirmação.", ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 1,
            [t1.Id], "VUNESP", "Concurso PDF", "Analista", 2025,
            null, "prova.pdf, questão 1", null, true, false), default));
        Assert.Equal(400, unconfirmedPdf.Status);

        // Succeeds with null SourceUrl and OfficialAnswerConfirmed = true
        var updatedPdf = await service.Update("alice", qPdf.Id, new(
            "Enunciado importado de PDF revisado e reativado com sucesso.", ["Alternativa A", "Alternativa B", "Alternativa C", "Alternativa D"], 3,
            [t1.Id], "VUNESP", "Concurso PDF", "Analista", 2025,
            null, "prova.pdf, questão 1", "Gabarito conferido no PDF.", true, true), default);
        Assert.True(updatedPdf.Available);
        Assert.Equal(2, updatedPdf.Version);
        Assert.Null(updatedPdf.SourceUrl);
    }

    [Fact]
    public async Task SetAvailabilityAndDeletePreserveHistoricalReportingAndEnforceOwnership()
    {
        var contest = await CreateContest("alice", "Concurso Ações");
        var topic = await CreateTopics().Create("alice", new("Raciocínio", null, contest.Id), default);
        var qAi = await SaveSample("alice", contest.Id, [topic.Id], QuestionOrigin.AiGenerated,
            "Questão de IA para testar alternância de disponibilidade e exclusão.");
        var qPrev = await SaveSample("alice", contest.Id, [topic.Id], QuestionOrigin.PreviousExam,
            "Questão oficial para testar exigência de confirmação ao reativar.");

        var service = CreateQuestions();
        // Deactivate and reactivate AI question (no version bump)
        var paused = await service.SetAvailability("alice", qAi.Id, new(false), default);
        Assert.False(paused.Available);
        Assert.Equal(1, paused.Version);
        var resumed = await service.SetAvailability("alice", qAi.Id, new(true), default);
        Assert.True(resumed.Available);
        Assert.Equal(1, resumed.Version);

        // PreviousExam requires OfficialAnswerConfirmed to reactivate from false -> true
        await service.Report("alice", qPrev.Id, new("Relato de gabarito."), default);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => service.SetAvailability("alice", qPrev.Id, new(true, false), default))).Status);
        var prevResumed = await service.SetAvailability("alice", qPrev.Id, new(true, true), default);
        Assert.True(prevResumed.Available);
        Assert.Equal(1, prevResumed.ReportCount);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => service.SetAvailability("bob", qAi.Id, new(false), default))).Status);

        // Review Focus #4: answer qAi in a session, report it, then DELETE it -> history & reporting stay intact!
        var study = CreateStudy();
        var session = await study.Start("alice", new([topic.Id], QuestionOrigin.AiGenerated, 1, contest.Id), default);
        await study.Answer("alice", session.Id, session.Items[0].Id, qAi.CorrectAlternativeId, default);
        await service.Report("alice", qAi.Id, new("Excluir após resposta."), default);

        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => service.Delete("bob", qAi.Id, default))).Status);
        await service.Delete("alice", qAi.Id, default);

        Assert.Null(await db.Questions.FindAsync(qAi.Id));
        Assert.Equal(0, await db.Reports.CountAsync(r => r.QuestionId == qAi.Id));

        var reporting = new ReportingService(new ReportingQueries(db));
        var perf = await reporting.Performance("alice", "30d", null, 0, default, contest.Id);
        Assert.Equal(1, perf.Summary.Answered);
        Assert.Equal(1, perf.Summary.Correct);
        var dash = await reporting.Dashboard("alice", default, contest.Id);
        Assert.Equal(1, dash.Answered);
        Assert.Equal(1, dash.Questions); // only qPrev remains available
        var reloadedSession = await study.Get("alice", session.Id, default);
        Assert.Single(reloadedSession.Items);
    }

    [Fact]
    public async Task HttpCrudFlowEnforcesAuthCsrfAndOwnership()
    {
        using var app = new ApiTestApplication();
        using var factory = app.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>())));
        using var alice = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var bob = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();

        await Register(alice, "alice-crud@example.invalid");
        await Register(bob, "bob-crud@example.invalid");

        Guid contestId, topicId, questionId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var aliceId = await context.Users.Where(u => u.Email == "alice-crud@example.invalid").Select(u => u.Id).SingleAsync();
            var notice = new ExamNotice
            {
                UserId = aliceId, Title = "Concurso CRUD", FileName = "edital.pdf",
                StorageName = "crud1", Sha256 = new string('d', 64), Role = "Cargo", Board = "VUNESP"
            };
            context.Notices.Add(notice);
            await context.SaveChangesAsync();
            contestId = notice.Id;

            var topics = new TopicService(new TopicRepository(context), context, new NoticeRepository(context));
            topicId = (await topics.Create(aliceId, new("Informática", null, contestId), default)).Id;
            var qs = new QuestionService(new QuestionRepository(context), new TopicRepository(context), context, topics, new NoticeRepository(context));
            var q = await qs.Save(aliceId, "Questão HTTP CRUD para edição e exclusão.", ["A", "B", "C"], 0, [topicId],
                QuestionOrigin.AiGenerated, "VUNESP", "Concurso CRUD", "", 2026, null, "prompt:crud", "gpt-test", "Explicação.", default, contestId);
            questionId = q.Id;
        }

        // GET detail
        var detail = await Body(await alice.GetAsync($"/api/questions/{questionId}"));
        Assert.Equal(1, detail.GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/questions/{questionId}")).StatusCode);

        // PUT update
        var updated = await Body(await alice.PutAsJsonAsync($"/api/questions/{questionId}", new
        {
            statement = "Questão HTTP CRUD atualizada com sucesso.",
            alternatives = new[] { "Nova A", "Nova B", "Nova C" },
            correctIndex = 2,
            topicIds = new[] { topicId },
            board = "VUNESP",
            exam = "Concurso CRUD",
            role = "Cargo",
            year = 2026,
            sourceUrl = (string?)null,
            sourceReference = (string?)null,
            rationale = "Nova explicação.",
            available = true,
            officialAnswerConfirmed = false
        }));
        Assert.Equal(2, updated.GetProperty("version").GetInt32());
        Assert.Equal(2, updated.GetProperty("correctIndex").GetInt32());

        // POST availability
        var toggled = await Body(await alice.PostAsJsonAsync($"/api/questions/{questionId}/availability", new { available = false }));
        Assert.False(toggled.GetProperty("available").GetBoolean());

        // DELETE without CSRF header -> 400
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.DeleteAsync($"/api/questions/{questionId}")).StatusCode);

        // DELETE with CSRF -> 204
        await Csrf(alice);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/questions/{questionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/questions/{questionId}")).StatusCode);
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

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Register(HttpClient client, string email)
    {
        await Csrf(client);
        await Body(await client.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Pessoa de teste",
            email,
            password = "TesteLocal2026"
        }));
        await Csrf(client);
    }
}
