using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class QuestionGenerationContextTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private readonly ExamNotice contest = new() { UserId = "alice", Title = "Concurso com dois cargos", Role = "Guarda Municipal",
        Board = "VUNESP", Sha256 = "mesmo-pdf", StorageName = "fixture.pdf" };
    private readonly ExamNotice otherRole = new() { UserId = "alice", Title = "Mesmo edital — Fiscal", Role = "Fiscal de Tributos",
        Board = "VUNESP", Sha256 = "mesmo-pdf", StorageName = "fixture.pdf" };
    private readonly FixtureAi ai = new();
    private readonly FixtureDocuments documents = new();
    private Topic topic = null!;
    private Topic discipline = null!;
    private TopicService Topics => new(new TopicRepository(db), db, new NoticeRepository(db));
    private QuestionService Questions => new(new QuestionRepository(db), new TopicRepository(db), db);
    private AiWorkflows Workflows => new(new NoticeRepository(db), new StudyRepository(db), db, ai, Topics, Questions,
        new JobService(new JobRepository(db), db, ai), documents, documents);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection)
            .ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>().Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice" }, new User { Id = "bob", UserName = "bob" });
        db.Notices.AddRange(contest, otherRole); await db.SaveChangesAsync();
        discipline = await Topics.Create("alice", new("Direito Constitucional", null, contest.Id), default);
        topic = await Topics.Create("alice", new("Direitos fundamentais", discipline.Id, contest.Id), default);
        var foreign = await Topics.Create("alice", new("Legislação tributária", null, otherRole.Id), default);
        contest.Topics.Add(new() { ExamNoticeId = contest.Id, TopicId = topic.Id, Page = 2, Evidence = "Direitos fundamentais e garantias individuais" });
        otherRole.Topics.Add(new() { ExamNoticeId = otherRole.Id, TopicId = foreign.Id, Page = 3, Evidence = "CONTEUDO EXCLUSIVO DO FISCAL" });
        await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task GenerationAndReviewReceiveTheSameRoleHierarchyAndVerifiedSyllabus(bool root)
    {
        var selected = root ? discipline : topic;
        var job = await Workflows.RequestGeneration("alice", new(selected.Id, "ignorada", 1, contest.Id), default);
        await Workflows.Process(job, default); await db.SaveChangesAsync();
        var scope = ai.GenerationContexts.Single().GetProperty("scope");
        Assert.Equal("Guarda Municipal", scope.GetProperty("selectedRole").GetString());
        Assert.Equal("Concurso com dois cargos", scope.GetProperty("contestTitle").GetString());
        Assert.Equal("Direito Constitucional", scope.GetProperty("discipline").GetString());
        Assert.Equal(root ? 1 : 2, scope.GetProperty("topicPath").GetArrayLength());
        Assert.Equal(topic.Id, scope.GetProperty("syllabus")[0].GetProperty("topicId").GetGuid());
        Assert.Equal(2, scope.GetProperty("syllabus")[0].GetProperty("page").GetInt32());
        Assert.DoesNotContain("CONTEUDO EXCLUSIVO DO FISCAL", scope.GetRawText());
        Assert.Contains("CONTEÚDO PROGRAMÁTICO — GUARDA MUNICIPAL", scope.GetProperty("pages")[0].GetProperty("text").GetString());
        Assert.Equal(scope.GetRawText(), ai.ReviewContexts.Single().GetProperty("scope").GetRawText());
        var question = await db.Questions.SingleAsync();
        Assert.Equal("Guarda Municipal", question.Role); Assert.Equal("VUNESP", question.Board);
        Assert.Equal(contest.Id, question.ContestId); Assert.NotNull(question.Rationale);
        Assert.Equal("prompt:questions-v5-batch-review", question.SourceReference);
        Assert.DoesNotContain("syllabus", JsonSerializer.Serialize(JobResponse.From(job)));
        Assert.Equal(JobStatus.Completed, job.Status);
    }

    [Fact]
    public async Task SamePdfCanGenerateForTwoRolesWithoutSharingSyllabusLinksOrQuestionMetadata()
    {
        var guardJob = await Workflows.RequestGeneration("alice", new(topic.Id, "", 1, contest.Id), default);
        await Workflows.Process(guardJob, default);
        var fiscal = (await Topics.List("alice", default, otherRole.Id)).Single();
        var fiscalJob = await Workflows.RequestGeneration("alice", new(fiscal.Id, "", 1, otherRole.Id), default);
        await Workflows.Process(fiscalJob, default); await db.SaveChangesAsync();
        var guard = ai.GenerationContexts[0].GetProperty("scope");
        var tax = ai.GenerationContexts[1].GetProperty("scope");
        Assert.Equal("Guarda Municipal", guard.GetProperty("selectedRole").GetString());
        Assert.Equal("Fiscal de Tributos", tax.GetProperty("selectedRole").GetString());
        Assert.Equal(fiscal.Id, tax.GetProperty("syllabus")[0].GetProperty("topicId").GetGuid());
        Assert.DoesNotContain("Direitos fundamentais", tax.GetProperty("syllabus").GetRawText());
        Assert.DoesNotContain("Legislação tributária", guard.GetProperty("syllabus").GetRawText());
        Assert.Equal("Guarda Municipal", (await db.Questions.SingleAsync(q => q.ContestId == contest.Id)).Role);
        Assert.Equal("Fiscal de Tributos", (await db.Questions.SingleAsync(q => q.ContestId == otherRole.Id)).Role);
    }

    [Fact]
    public async Task ReviewCanRejectAQuestionWhoseContentBelongsToAnotherRole()
    {
        ai.Approve = false;
        var job = await Workflows.RequestGeneration("alice", new(topic.Id, "", 1, contest.Id), default);
        await Workflows.Process(job, default);
        Assert.Empty(await db.Questions.ToListAsync()); Assert.Equal(JobStatus.Partial, job.Status);
        Assert.Contains("exclusivo de outro cargo", ai.ReviewInstructions);
        Assert.Equal("Guarda Municipal", ai.ReviewContexts.Single().GetProperty("scope").GetProperty("selectedRole").GetString());
    }

    [Fact]
    public async Task RetryPreservesTheOriginalRoleContextAndConfirmedQuestionsWithoutRegenerating()
    {
        var job = await Workflows.RequestGeneration("alice", new(topic.Id, "", 2, contest.Id), default);
        ai.FailReviewAt = 1;
        await Assert.ThrowsAsync<AppException>(() => Workflows.Process(job, default));
        Assert.Equal(0, await db.Questions.CountAsync());
        var saved = JsonSerializer.Deserialize<GenerationCheckpoint>(job.Checkpoint!)!;
        Assert.Equal("Guarda Municipal", saved.Context!.SelectedRole);
        contest.Role = "Nome alterado durante a interrupção";
        await db.SaveChangesAsync();
        ai.FailReviewAt = 0;
        await Workflows.Process(job, default); await db.SaveChangesAsync();
        Assert.Equal(2, await db.Questions.CountAsync()); Assert.Single(ai.GenerationContexts);
        Assert.Equal(1, documents.Reads);
        Assert.All(await db.Questions.ToListAsync(), q => Assert.Equal("Guarda Municipal", q.Role));
        Assert.All(ai.ReviewContexts, context => Assert.Equal("Guarda Municipal", context.GetProperty("scope").GetProperty("selectedRole").GetString()));
    }

    [Fact]
    public async Task SyllabusEvidenceMustStillExistInTheOriginalPdfBeforeCallingAi()
    {
        contest.Topics[0].Evidence = "Trecho que não está no edital"; await db.SaveChangesAsync();
        var job = await Workflows.RequestGeneration("alice", new(topic.Id, "", 1, contest.Id), default);
        var error = await Assert.ThrowsAsync<AppException>(() => Workflows.Process(job, default));
        Assert.Equal(422, error.Status); Assert.Contains("conferir o trecho", error.Message);
        Assert.Empty(ai.GenerationContexts); Assert.Empty(await db.Questions.ToListAsync());
    }

    [Fact]
    public async Task ManualTopicKeepsRoleAndDisciplineWithoutInventingSyllabusEvidence()
    {
        var manual = await Topics.Create("alice", new("Tema manual", discipline.Id, contest.Id), default);
        var job = await Workflows.RequestGeneration("alice", new(manual.Id, "", 1, contest.Id), default);
        await Workflows.Process(job, default);
        var scope = ai.GenerationContexts.Single().GetProperty("scope");
        Assert.Equal("Guarda Municipal", scope.GetProperty("selectedRole").GetString());
        Assert.Equal(0, scope.GetProperty("syllabus").GetArrayLength());
        Assert.Equal(0, scope.GetProperty("pages").GetArrayLength()); Assert.Equal(0, documents.Reads);
    }

    [Fact]
    public async Task GenerationCannotLoadAnotherUsersTopicOrUseAnotherContestsPayload()
    {
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestGeneration("bob", new(topic.Id, "", 1, contest.Id), default))).Status);
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateQuestions, ContestId = otherRole.Id,
            Payload = JsonSerializer.Serialize(new GenerateInput(topic.Id, "VUNESP", 1, otherRole.Id)) };
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Workflows.Process(job, default))).Status);
        Assert.Empty(ai.GenerationContexts); Assert.Equal(0, documents.Reads);
    }

    [Theory]
    [InlineData(true)][InlineData(false)]
    public async Task RoleSpecificExplanationIsOnlyRevealedAfterTheAnswerAndSurvivesReload(bool correct)
    {
        var job = await Workflows.RequestGeneration("alice", new(topic.Id, "", 1, contest.Id), default);
        await Workflows.Process(job, default);
        var study = new StudyService(new StudyRepository(db), new QuestionRepository(db), Topics, db);
        var session = await study.Start("alice", new([topic.Id], QuestionOrigin.AiGenerated, 1, contest.Id), default);
        var item = session.Items.Single();
        var before = StudyService.ItemView(item); Assert.Null(before.PreparedExplanation); Assert.Null(before.CorrectAlternativeId);
        var snapshot = QuestionSnapshot.Parse(item.Snapshot);
        var choice = correct ? snapshot.CorrectAlternativeId : snapshot.Alternatives.First(a => a.Id != snapshot.CorrectAlternativeId).Id;
        var answer = StudyService.ItemView(await study.Answer("alice", session.Id, item.Id, choice, default));
        Assert.Equal(correct, answer.IsCorrect); Assert.Equal(snapshot.Rationale, answer.PreparedExplanation);
        var calls = ai.ReviewContexts.Count;
        db.ChangeTracker.Clear();
        Assert.Equal(answer.PreparedExplanation, StudyService.View(await study.Get("alice", session.Id, default)).Items[0].PreparedExplanation);
        Assert.Equal(calls, ai.ReviewContexts.Count);
    }

    private sealed class FixtureAi : IAiClient
    {
        public bool Configured => true;
        public string Model => "fixture-model";
        public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public bool Approve { get; set; } = true;
        public int FailReviewAt { get; set; }
        public string ReviewInstructions { get; private set; } = "";
        public List<JsonElement> GenerationContexts { get; } = [];
        public List<JsonElement> ReviewContexts { get; } = [];
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false,
            IReadOnlyCollection<string>? searchDomains = null)
        {
            var context = JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web);
            if (typeof(T) == typeof(GenerationBatchReview))
            {
                ReviewInstructions = instructions; ReviewContexts.Add(context);
                if (ReviewContexts.Count == FailReviewAt) throw new AppException(503, "Interrupção sintética na revisão");
                return Task.FromResult((T)(object)new GenerationBatchReview(context.GetProperty("questions").EnumerateArray()
                    .Select(q => new GenerationReviewItem(q.GetProperty("index").GetInt32(), Approve, 1, Approve ? "approved" : "scope_mismatch")).ToArray()));
            }
            GenerationContexts.Add(context);
            return Task.FromResult((T)(object)new GeneratedBatch(Enumerable.Range(1, context.GetProperty("count").GetInt32())
                .Select(n => new GeneratedQuestion($"Questão sintética {n} sobre direitos fundamentais no cargo informado.",
                    ["Alternativa incorreta", "Alternativa correta"], 1,
                    "Explicação sintética: a alternativa correta protege a garantia constitucional; a outra a contraria.")).ToArray()));
        }
    }
    private sealed class FixtureDocuments : INoticeFileStorage, IPdfTextExtractor
    {
        public int Reads { get; private set; }
        public Task<Stream> OpenReadAsync(string storageName, CancellationToken ct) { Reads++; return Task.FromResult<Stream>(new MemoryStream()); }
        public Task SaveAsync(string storageName, ReadOnlyMemory<byte> contents, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string storageName, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream content, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PdfPageText>>([
                new(1, "Edital com dois cargos: Guarda Municipal e Fiscal de Tributos. Conteúdos específicos em seções separadas."),
                new(2, "CONTEÚDO PROGRAMÁTICO — GUARDA MUNICIPAL. Direito Constitucional: Direitos fundamentais e garantias individuais."),
                new(3, "FISCAL DE TRIBUTOS — CONTEUDO EXCLUSIVO DO FISCAL. Legislação tributária.")]);
    }
}
