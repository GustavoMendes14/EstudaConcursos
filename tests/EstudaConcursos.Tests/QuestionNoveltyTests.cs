using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class QuestionNoveltyTests : IAsyncLifetime
{
    private readonly string file = Path.Combine(Path.GetTempPath(), "estuda-novelty-" + Guid.NewGuid().ToString("N") + ".db");
    private StudyDbContext db = null!;
    private readonly NoveltyAi ai = new();
    private readonly ExamNotice contest = new() { UserId = "alice", Title = "Concurso sintético", Role = "Cargo", Board = "VUNESP", Sha256 = "one" };
    private Topic topic = null!;
    private StudyDbContext Context() => new(new DbContextOptionsBuilder<StudyDbContext>()
        .UseSqlite("Data Source=" + file + ";Pooling=False;Default Timeout=10")
        .ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>().Options);
    private static TopicService Topics(StudyDbContext context) => new(new TopicRepository(context), context, new NoticeRepository(context));
    private static QuestionService Questions(StudyDbContext context) => new(new QuestionRepository(context), new TopicRepository(context), context);
    private static AiWorkflows Workflows(StudyDbContext context, NoveltyAi client, IUnitOfWork? work = null) =>
        new(new NoticeRepository(context), new StudyRepository(context), work ?? context, client, Topics(context), Questions(context),
            new JobService(new JobRepository(context), context, client), new NoDocuments(), new NoDocuments());
    public async Task InitializeAsync()
    {
        db = Context(); await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice" }, new User { Id = "bob", UserName = "bob" });
        db.Notices.Add(contest); await db.SaveChangesAsync();
        topic = await Topics(db).Create("alice", new("Tema de teste", null, contest.Id), default);
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); File.Delete(file); }
    private Task<BackgroundJob> Request(int count, bool all = false) => Workflows(db, ai)
        .RequestGeneration("alice", new(all ? Guid.Empty : topic.Id, "", count, contest.Id, all), default);
    private Task<Question> Existing(string statement, string[]? alternatives = null, Guid? topicId = null, string user = "alice", Guid? contestId = null) =>
        Questions(db).Save(user, statement, alternatives ?? ["Não", "Sim"], 1, [topicId ?? topic.Id], QuestionOrigin.AiGenerated,
            "VUNESP", "Fixture", "Cargo", null, null, "fixture", "fixture-model", "Explicação sintética da resposta correta e das alternativas.", default, contestId ?? contest.Id);
    private static GeneratedQuestion Candidate(string statement, string[]? alternatives = null) => new(statement,
        alternatives ?? ["Não", "Sim"], 1, "Explicação sintética da resposta correta e das alternativas.");

    [Fact]
    public async Task TwentyQuestionsAreGeneratedInSmallBatchesAndAllAreNew()
    {
        var job = await Request(20);
        await Workflows(db, ai).Process(job, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(20, await db.Questions.CountAsync());
        Assert.Equal([5, 5, 5, 5], ai.GenerationContexts.Select(c => c.GetProperty("count").GetInt32()).ToArray());
        Assert.Equal(4, ai.ReviewCalls);
        Assert.Contains("correctIndex começa em zero", ai.LastReviewInstructions);
        var performance = JsonDocument.Parse(job.Result!).RootElement.GetProperty("performance");
        Assert.Equal(4, performance.GetProperty("generationCalls").GetInt32());
        Assert.Equal(4, performance.GetProperty("reviewCalls").GetInt32());
        Assert.Equal(20, JsonDocument.Parse(job.Result!).RootElement.GetProperty("accepted").GetInt32());
        Assert.Equal(20, (await db.Questions.ToListAsync()).Select(q => QuestionNovelty.StatementKey(q.Statement)).Distinct().Count());
    }

    [Theory]
    [InlineData(0)][InlineData(21)]
    public async Task CountsOutsideOneToTwentyAreRejectedBeforeQueuing(int count)
    {
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Request(count))).Status);
        Assert.Empty(await db.Jobs.ToListAsync());
    }

    [Fact]
    public async Task BatchForEveryTopicKeepsTwentyAndDoesNotReuseAnActiveBatchWithFive()
    {
        await Topics(db).Create("alice", new("Segundo tema", null, contest.Id), default);
        var batch = await Request(20, true);
        var children = await new JobRepository(db).ChildrenAsync("alice", batch.Id, default);
        Assert.Equal(2, children.Count);
        Assert.All(children, child => Assert.Equal(20, JsonSerializer.Deserialize<GenerateInput>(child.Payload)!.Count));
        Assert.Equal(batch.Id, (await Request(20, true)).Id);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Request(5, true))).Status);
    }

    [Fact]
    public async Task ExistingNormalizedStatementIsExcludedEvenIfAlternativesAreReorderedAndTopicDiffers()
    {
        var other = await Topics(db).Create("alice", new("Outro tema", null, contest.Id), default);
        var saved = await Existing("Questão já existente: qual é a garantia?", ["Uma", "Duas"], other.Id);
        ai.Batches.Enqueue(new([Candidate("  QUESTAO   JA EXISTENTE: QUAL E A GARANTIA?  ", ["Duas", "Uma"])]));
        var job = await Request(1); await Workflows(db, ai).Process(job, default);
        Assert.Equal(2, await db.Questions.CountAsync()); Assert.Equal(1, ai.ReviewCalls);
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal(1, result.RootElement.GetProperty("accepted").GetInt32());
        Assert.Equal(1, result.RootElement.GetProperty("duplicates").GetInt32());
        var previous = ai.GenerationContexts[0].GetProperty("previousQuestions");
        Assert.Equal(saved.Statement, previous[0].GetProperty("statement").GetString());
        Assert.DoesNotContain("correct", previous.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await db.Questions.CountAsync(q => q.Id == saved.Id));
    }

    [Fact]
    public async Task RepeatsInsideTheSameBatchDoNotCountAndAreReplacedInAnotherRound()
    {
        ai.Batches.Enqueue(new([Candidate("Questão repetida dentro do mesmo lote."), Candidate("Questão repetida dentro do mesmo lote.")]));
        var job = await Request(2); await Workflows(db, ai).Process(job, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(2, await db.Questions.CountAsync());
        Assert.Equal(2, ai.GenerationContexts.Count); Assert.Equal(2, ai.ReviewCalls);
        Assert.Equal(1, JsonDocument.Parse(job.Result!).RootElement.GetProperty("duplicates").GetInt32());
        Assert.NotEqual(0, ai.GenerationContexts[1].GetProperty("previousQuestions").GetArrayLength());
    }

    [Fact]
    public async Task PersistentDuplicatesEndAsPartialWithoutInflatingTheAcceptedCount()
    {
        const string statement = "Questão que já foi salva e não pode contar outra vez.";
        await Existing(statement);
        for (var i = 0; i < 3; i++) ai.Batches.Enqueue(new([Candidate(statement)]));
        var job = await Request(1); await Workflows(db, ai).Process(job, default);
        Assert.Equal(JobStatus.Partial, job.Status); Assert.Equal(1, await db.Questions.CountAsync());
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal(0, result.RootElement.GetProperty("accepted").GetInt32());
        Assert.Equal(1, result.RootElement.GetProperty("missing").GetInt32());
        Assert.Equal(2, result.RootElement.GetProperty("duplicates").GetInt32()); Assert.Equal(0, ai.ReviewCalls);
    }

    [Fact]
    public async Task TwentyQuestionTaskResumesTheConfirmedBatchWithoutDuplicatingItsPrefix()
    {
        var job = await Request(20); ai.FailReviewAt = 2;
        await Assert.ThrowsAsync<AppException>(() => Workflows(db, ai).Process(job, default));
        Assert.Equal(5, await db.Questions.CountAsync()); Assert.Equal(2, ai.GenerationContexts.Count);
        var checkpoint = JsonSerializer.Deserialize<GenerationCheckpoint>(job.Checkpoint!)!;
        Assert.Equal(5, checkpoint.Accepted); Assert.Equal(2, checkpoint.Round); Assert.Equal(0, checkpoint.Processed);
        ai.FailReviewAt = 0;
        await Workflows(db, ai).Process(job, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(20, await db.Questions.CountAsync());
        Assert.Equal(4, ai.GenerationContexts.Count);
    }

    [Fact]
    public async Task AQuestionSavedWhileTheAiIsReviewingIsDetectedBeforePublication()
    {
        const string statement = "Questão publicada por outra tarefa enquanto a IA revisava.";
        ai.Batches.Enqueue(new([Candidate(statement)]));
        ai.BeforeReview = async () => { ai.BeforeReview = null; await Existing(statement); };
        var job = await Request(1); await Workflows(db, ai).Process(job, default);
        Assert.Equal(2, await db.Questions.CountAsync());
        Assert.Equal(1, JsonDocument.Parse(job.Result!).RootElement.GetProperty("duplicates").GetInt32());
        Assert.Equal(1, JsonDocument.Parse(job.Result!).RootElement.GetProperty("accepted").GetInt32());
    }

    [Fact]
    public async Task OtherUsersAndOtherContestsDoNotBecomeExclusions()
    {
        var otherContest = new ExamNotice { UserId = "alice", Sha256 = "other", Board = "VUNESP" };
        db.Notices.Add(otherContest); await db.SaveChangesAsync();
        var otherTopic = await Topics(db).Create("alice", new("Outro concurso", null, otherContest.Id), default);
        var bob = await Topics(db).Create("bob", new("Tema privado", null), default);
        await Existing("Enunciado privado de outro concurso.", topicId: otherTopic.Id, contestId: otherContest.Id);
        await Questions(db).Save("bob", "Enunciado privado de outra pessoa.", ["Não", "Sim"], 1, [bob.Id],
            QuestionOrigin.AiGenerated, "VUNESP", "", "", null, null, "fixture", "fixture", "Explicação somente de teste.", default);
        var job = await Request(1); await Workflows(db, ai).Process(job, default);
        Assert.Equal(0, ai.GenerationContexts[0].GetProperty("previousQuestions").GetArrayLength());
        Assert.Equal(0, ai.ReviewContexts[0].GetProperty("previousQuestions").GetArrayLength());
    }

    [Fact]
    public async Task ConcurrentGenerationsCannotPublishTheSameStatementTwice()
    {
        var first = await Request(1); var second = await Request(1);
        using var one = Context(); using var two = Context();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        async Task Meet() { if (Interlocked.Increment(ref arrivals) == 2) ready.SetResult(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        var aiOne = new NoveltyAi { BeforeReview = Meet };
        var aiTwo = new NoveltyAi { BeforeReview = Meet };
        var jobOne = await one.Jobs.SingleAsync(j => j.Id == first.Id);
        var jobTwo = await two.Jobs.SingleAsync(j => j.Id == second.Id);
        await Task.WhenAll(Workflows(one, aiOne).Process(jobOne, default), Workflows(two, aiTwo).Process(jobTwo, default));
        var stored = await db.Questions.AsNoTracking().ToListAsync();
        Assert.Equal(2, stored.Count); Assert.Equal(2, stored.Select(q => QuestionNovelty.StatementKey(q.Statement)).Distinct().Count());
        Assert.Equal(2, JsonSerializer.Deserialize<GenerationCheckpoint>(jobOne.Checkpoint!)!.Accepted + JsonSerializer.Deserialize<GenerationCheckpoint>(jobTwo.Checkpoint!)!.Accepted);
        Assert.Equal(1, JsonSerializer.Deserialize<GenerationCheckpoint>(jobOne.Checkpoint!)!.Duplicates + JsonSerializer.Deserialize<GenerationCheckpoint>(jobTwo.Checkpoint!)!.Duplicates);
    }

    [Fact]
    public async Task FailureAfterFlushingTheQuestionRollsBackItsCheckpointAndCanResume()
    {
        var job = await Request(1);
        await Assert.ThrowsAsync<AppException>(() => Workflows(db, ai, new FailAfterFlush(db)).Process(job, default));
        using var fresh = Context();
        Assert.Equal(0, await fresh.Questions.CountAsync());
        var saved = await fresh.Jobs.SingleAsync(j => j.Id == job.Id);
        Assert.Equal(0, JsonSerializer.Deserialize<GenerationCheckpoint>(saved.Checkpoint!)!.Accepted);
        await Workflows(fresh, ai).Process(saved, default);
        Assert.Equal(1, await fresh.Questions.CountAsync()); Assert.Single(ai.GenerationContexts);
        Assert.Equal(1, ai.ReviewCalls);
    }

    [Fact]
    public async Task SavedBatchReviewSurvivesPublicationFailureWithoutReviewingThePrefixAgain()
    {
        var job = await Request(5);
        await Assert.ThrowsAsync<AppException>(() => Workflows(db, ai, new FailAfterFlush(db, 2)).Process(job, default));
        using var fresh = Context();
        Assert.Equal(1, await fresh.Questions.CountAsync());
        var saved = await fresh.Jobs.SingleAsync(j => j.Id == job.Id);
        var checkpoint = JsonSerializer.Deserialize<GenerationCheckpoint>(saved.Checkpoint!)!;
        Assert.Equal(1, checkpoint.Processed); Assert.Equal(5, checkpoint.Reviews!.Length);
        await Workflows(fresh, ai).Process(saved, default);
        Assert.Equal(5, await fresh.Questions.CountAsync()); Assert.Equal(1, ai.ReviewCalls);
        Assert.Single(ai.GenerationContexts);
    }

    [Theory]
    [InlineData("missing")][InlineData("duplicate")][InlineData("outside")][InlineData("answer")][InlineData("null")]
    public async Task IncompleteOrInvalidBatchReviewDoesNotPublishAndRetriesOnlyTheReview(string kind)
    {
        ai.ReviewFactory = _ => new(kind switch {
            "missing" => [new(0, true, 1, "approved")],
            "duplicate" => [new(0, true, 1, "approved"), new(0, true, 1, "approved")],
            "answer" => [new(0, true, 99, "approved"), new(1, true, 1, "approved")],
            "null" => null!,
            _ => [new(0, true, 1, "approved"), new(99, true, 1, "approved")]
        });
        var job = await Request(2);
        Assert.Equal(422, (await Assert.ThrowsAsync<AppException>(() => Workflows(db, ai).Process(job, default))).Status);
        Assert.Equal(0, await db.Questions.CountAsync());
        Assert.Null(JsonSerializer.Deserialize<GenerationCheckpoint>(job.Checkpoint!)!.Reviews);
        ai.ReviewFactory = null;
        await Workflows(db, ai).Process(job, default);
        Assert.Equal(2, await db.Questions.CountAsync()); Assert.Single(ai.GenerationContexts);
        Assert.Equal(2, ai.ReviewCalls);
    }

    [Fact]
    public async Task BatchReviewUsesIndicesAndRecordsSeparateReasonsWithoutRejectingApprovedSiblings()
    {
        ai.ReviewFactory = json => new(json.GetProperty("questions").EnumerateArray().Reverse().Select(q => {
            var index = q.GetProperty("index").GetInt32();
            if (ai.GenerationContexts.Count == 1 && index == 1) return new GenerationReviewItem(index, false, 1, "scope_mismatch");
            return new GenerationReviewItem(index, true, ai.GenerationContexts.Count == 1 && index == 2 ? 0 : 1, "approved");
        }).ToArray());
        var job = await Request(5); await Workflows(db, ai).Process(job, default);
        Assert.Equal(5, await db.Questions.CountAsync()); Assert.Equal(2, ai.ReviewCalls);
        using var result = JsonDocument.Parse(job.Result!);
        var reasons = result.RootElement.GetProperty("rejectionReasons");
        Assert.Equal(1, reasons.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "scope_mismatch").GetProperty("count").GetInt32());
        Assert.Equal(1, reasons.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "incorrect_answer").GetProperty("count").GetInt32());
        Assert.Equal(2, ai.GenerationContexts[1].GetProperty("rejectionFeedback").GetArrayLength());
        Assert.DoesNotContain("Questão nova da rodada", job.Result!);
        Assert.DoesNotContain("correctIndex", job.Result!);
        Assert.DoesNotContain("Statement", job.Result!);
    }

    [Fact]
    public async Task RepeatedRejectionStopsAfterTwoEmptyRoundsAndDoesNotExposeModelSuppliedCodes()
    {
        const string unsafeCode = "<img src=x onerror=alert(1)> Bearer private.secret";
        ai.ReviewFactory = json => new(json.GetProperty("questions").EnumerateArray()
            .Select(q => new GenerationReviewItem(q.GetProperty("index").GetInt32(), false, 1, unsafeCode)).ToArray());
        var job = await Request(20); await Workflows(db, ai).Process(job, default);
        Assert.Equal(JobStatus.Partial, job.Status); Assert.Equal(0, await db.Questions.CountAsync());
        Assert.Equal(2, ai.GenerationContexts.Count); Assert.Equal(2, ai.ReviewCalls);
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal("no_progress", result.RootElement.GetProperty("stopReason").GetString());
        Assert.Equal(10, result.RootElement.GetProperty("rejected").GetInt32());
        Assert.Equal("other", result.RootElement.GetProperty("rejectionReasons")[0].GetProperty("code").GetString());
        Assert.DoesNotContain("private.secret", job.Result!); Assert.DoesNotContain("onerror", job.Checkpoint!);
    }

    [Fact]
    public async Task StructurallyInvalidCandidateIsRejectedWithoutSpendingAReviewCall()
    {
        ai.Batches.Enqueue(new([Candidate("Questão sem explicação utilizável.") with { Rationale = "" }]));
        var job = await Request(1); await Workflows(db, ai).Process(job, default);
        Assert.Equal(1, ai.ReviewCalls); Assert.Equal(2, ai.GenerationContexts.Count);
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal("missing_explanation", result.RootElement.GetProperty("rejectionReasons")[0].GetProperty("code").GetString());
        Assert.Equal(1, await db.Questions.CountAsync());
    }

    private sealed class FailAfterFlush(StudyDbContext context, int questionNumber = 1) : IUnitOfWork
    {
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default) => context.ExecuteInTransactionAsync(operation, ct);
        public async Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            var question = context.ChangeTracker.Entries<Question>().Any(q => q.State == EntityState.Added) &&
                context.Questions.Count() + 1 == questionNumber;
            var count = await context.SaveChangesAsync(ct);
            if (question) throw new AppException(503, "Falha sintética depois do flush, antes do commit.");
            return count;
        }
    }

    private sealed class NoveltyAi : IAiClient
    {
        public bool Configured => true;
        public string Model => "fixture";
        public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public Queue<GeneratedBatch> Batches { get; } = new();
        public List<JsonElement> GenerationContexts { get; } = [];
        public List<JsonElement> ReviewContexts { get; } = [];
        public int ReviewCalls { get; private set; }
        public int FailReviewAt { get; set; }
        public Func<Task>? BeforeReview { get; set; }
        public Func<JsonElement, GenerationBatchReview>? ReviewFactory { get; set; }
        public string LastReviewInstructions { get; private set; } = "";
        public async Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false,
            IReadOnlyCollection<string>? searchDomains = null)
        {
            var json = JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web);
            if (typeof(T) == typeof(GenerationBatchReview))
            {
                LastReviewInstructions = instructions;
                ReviewCalls++; ReviewContexts.Add(json);
                if (ReviewCalls == FailReviewAt) throw new AppException(503, "Falha sintética na revisão.");
                if (BeforeReview is { } action) { BeforeReview = null; await action(); }
                if (ReviewFactory is not null) return (T)(object)ReviewFactory(json);
                return (T)(object)new GenerationBatchReview(json.GetProperty("questions").EnumerateArray()
                    .Select(q => new GenerationReviewItem(q.GetProperty("index").GetInt32(), true, 1, "approved")).ToArray());
            }
            GenerationContexts.Add(json);
            return (T)(object)(Batches.Count > 0 ? Batches.Dequeue() : new GeneratedBatch(
                Enumerable.Range(0, json.GetProperty("count").GetInt32())
                    .Select(i => Candidate($"Questão nova da rodada {GenerationContexts.Count} com número {i}." )).ToArray()));
        }
    }
    private sealed class NoDocuments : INoticeFileStorage, IPdfTextExtractor
    {
        public Task<Stream> OpenReadAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveAsync(string name, ReadOnlyMemory<byte> contents, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string name, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream content, CancellationToken ct) => throw new NotSupportedException();
    }
}
