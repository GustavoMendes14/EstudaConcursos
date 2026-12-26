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

public sealed class SimulationTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private readonly FakeAi ai = new();
    private readonly ExamNotice contest = new() { UserId = "alice", Title = "Concurso sintético", Role = "Cargo fixture", Board = "Banca fixture" };
    private Topic topic = null!;
    private JobService Jobs => new(new JobRepository(db), db, ai);
    private SimulationService Service => new(new NoticeRepository(db), new StudyRepository(db), new TopicRepository(db), new JobRepository(db), Jobs, ai, new Files(), new Pdf(), db);
    private SimulationPlan Plan(int count = 3) => new(count, 60, [new("Matemática", count, 2, [topic.Id])]);
    private StudyDbContext Context() => new(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection)
        .ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>().Options);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync(); db = Context(); await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice" }, new User { Id = "bob", UserName = "bob" });
        db.Notices.Add(contest); await db.SaveChangesAsync();
        topic = await new TopicService(new TopicRepository(db), db, new NoticeRepository(db)).Create("alice", new("Matemática", null, contest.Id), default);
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    private async Task<(BackgroundJob Parent, StudySession Session)> Generate(SimulationPlan? plan = null)
    {
        var parent = await Service.Generate("alice", new(contest.Id, plan ?? Plan()), default);
        return await Complete(parent);
    }
    private async Task<(BackgroundJob Parent, StudySession Session)> Complete(BackgroundJob parent)
    {
        foreach (var child in await db.Jobs.Where(j => j.ParentJobId == parent.Id).ToListAsync())
        {
            await Service.Process(child, default); child.Status = JobStatus.Completed; child.Attempts = 1;
        }
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default, Service);
        var session = await db.Sessions.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.GenerationJobId == parent.Id);
        return (parent, session);
    }
    [Fact]
    public async Task RetakeCopiesSnapshotsResetsAnswersAndTimerWithoutAiAndPreservesPriorAttempt()
    {
        var (_, original) = await Generate();
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service.Retake("alice", original.Id, default))).Status);
        await Service.Start("alice", original.Id, default);
        var item = original.Items.OrderBy(i => i.Position).First();
        await Service.Answer("alice", original.Id, item.Id, QuestionSnapshot.Parse(item.Snapshot).CorrectAlternativeId, default);
        var finished = await Service.Finish("alice", original.Id, default); var calls = ai.Calls;
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service.Retake("bob", original.Id, default))).Status);
        var copy = await Service.Retake("alice", original.Id, default);
        Assert.NotEqual(original.Id, copy.Id); Assert.Null(copy.StartedAt); Assert.Null(copy.FinishedAt);
        Assert.Null(copy.Deadline); Assert.Null(copy.Result); Assert.Empty(copy.Items); Assert.Equal(calls, ai.Calls);
        var persisted = await db.Sessions.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.Id == copy.Id);
        Assert.Null(persisted.GenerationJobId); Assert.Equal(original.SimulationPlan, persisted.SimulationPlan);
        Assert.Equal(original.Items.OrderBy(i => i.Position).Select(i => i.Snapshot), persisted.Items.OrderBy(i => i.Position).Select(i => i.Snapshot));
        Assert.All(persisted.Items, i => { Assert.Null(i.SelectedAlternativeId); Assert.Null(i.AnsweredAt); Assert.Null(i.IsCorrect); Assert.DoesNotContain(original.Items, old => old.Id == i.Id); });
        var started = await Service.Start("alice", copy.Id, default);
        Assert.All(started.Items, i => { Assert.Null(i.CorrectAlternativeId); Assert.Null(i.Explanation); Assert.Null(i.PreparedExplanation); });
        Assert.True(started.Deadline > started.StartedAt);
        var newItem = started.Items[0];
        await Service.Answer("alice", copy.Id, newItem.Id, QuestionSnapshot.Parse(item.Snapshot).CorrectAlternativeId, default);
        Assert.Equal(finished.Result!.Score, (await Service.Finish("alice", copy.Id, default)).Result!.Score);
        Assert.Equal(finished.FinishedAt, (await Service.Get("alice", original.Id, default)).FinishedAt);
        Assert.Equal(finished.Items[0].AnsweredAt, (await Service.Get("alice", original.Id, default)).Items[0].AnsweredAt);
        Assert.Equal(2, (await Service.List("alice", contest.Id, default)).Count); Assert.Equal(calls, ai.Calls);
    }
    [Fact]
    public async Task PartsHaveExclusiveRangesAndOnlyCompleteSimulationIsPublished()
    {
        var parent = await Service.Generate("alice", new(contest.Id, Plan(12)), default);
        var children = await db.Jobs.Where(j => j.ParentJobId == parent.Id).ToListAsync();
        Assert.Equal(3, children.Count);
        var slots = children.SelectMany(c => { var p = JsonSerializer.Deserialize<SimulationPartInput>(c.Payload)!; return Enumerable.Range(p.Offset, p.Count); }).ToArray();
        Assert.Equal(Enumerable.Range(0, 12), slots.Order());
        Assert.Empty(await Service.List("alice", contest.Id, default));
        Assert.NotEqual(parent.Id, (await Service.Generate("alice", new(contest.Id, Plan(12)), default)).Id);
        var (completed, session) = await Complete(parent);
        Assert.Equal(JobStatus.Completed, completed.Status); Assert.Equal(12, session.Items.Count);
        Assert.Equal(12, session.Items.Select(i => i.QuestionId).Distinct().Count());
        Assert.Empty(await db.Questions.ToListAsync());
        var view = await Service.Get("alice", session.Id, default);
        Assert.Empty(view.Items); Assert.Null(view.Result);
        var job = await Jobs.Get("alice", parent.Id, default);
        Assert.All(job.Children!, child => Assert.DoesNotContain("correctAlternativeId", JsonSerializer.Serialize(child.Result), StringComparison.OrdinalIgnoreCase));
    }
    [Fact]
    public async Task AnswersStayHiddenUntilFinishAndCorrectionUsesSnapshot()
    {
        var (_, session) = await Generate();
        var opened = await Service.Start("alice", session.Id, default);
        Assert.Equal(3, opened.Items.Count);
        var item = session.Items.OrderBy(i => i.Position).First();
        var snapshot = QuestionSnapshot.Parse(item.Snapshot);
        var answered = await Service.Answer("alice", session.Id, item.Id, snapshot.CorrectAlternativeId, default);
        Assert.Null(answered.Result);
        Assert.All(answered.Items, i => { Assert.Null(i.CorrectAlternativeId); Assert.Null(i.IsCorrect); Assert.Null(i.Explanation); Assert.Null(i.PreparedExplanation); });
        Assert.Equal(snapshot.CorrectAlternativeId, answered.Items[0].SelectedAlternativeId);
        var repeated = await Service.Answer("alice", session.Id, item.Id, snapshot.CorrectAlternativeId, default);
        Assert.Equal(answered.Items[0].AnsweredAt, repeated.Items[0].AnsweredAt);
        await Assert.ThrowsAsync<AppException>(() => Service.Answer("alice", session.Id, item.Id, snapshot.Alternatives[0].Id, default));
        var result = await Service.Finish("alice", session.Id, default);
        Assert.Equal(33.33m, result.Result!.Score); Assert.Equal(2, result.Result.Unanswered);
        Assert.Equal(snapshot.CorrectAlternativeId, result.Items[0].CorrectAlternativeId);
        Assert.Contains("Explicação", result.Items[0].Explanation);
        Assert.All(result.Items, i => Assert.NotNull(i.PreparedExplanation));
        Assert.Equal(result.FinishedAt, (await Service.Finish("alice", session.Id, default)).FinishedAt);
        var remaining = session.Items.OrderBy(i => i.Position).Last();
        await Assert.ThrowsAsync<AppException>(() => Service.Answer("alice", session.Id, remaining.Id, QuestionSnapshot.Parse(remaining.Snapshot).CorrectAlternativeId, default));
        Assert.Equal(4, ai.Calls); // one generation and three independent reviews; no AI for correction/feedback
    }
    [Fact]
    public async Task LegacyRoutesAndReportsCannotExposeSimulationAnswers()
    {
        var (_, session) = await Generate(); await Service.Start("alice", session.Id, default);
        var item = session.Items[0];
        await Service.Answer("alice", session.Id, item.Id, QuestionSnapshot.Parse(item.Snapshot).CorrectAlternativeId, default);
        var study = new StudyService(new StudyRepository(db), new QuestionRepository(db), new TopicService(new TopicRepository(db), db), db);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => study.Get("alice", session.Id, default))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => study.Answer("alice", session.Id, item.Id, Guid.NewGuid(), default))).Status);
        Assert.Equal(0, (await new ReportingQueries(db).GetTotalsAsync("alice", default, contest.Id)).Answered);
        Assert.Empty((await new ReportingQueries(db).GetHistoryAsync("alice", 1, default, contest.Id)).Items);
        var workflows = new AiWorkflows(new NoticeRepository(db), new StudyRepository(db), db, ai,
            new TopicService(new TopicRepository(db), db), new QuestionService(new QuestionRepository(db), new TopicRepository(db), db), Jobs, new Files(), new Pdf());
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => workflows.Explain("alice", session.Id, item.Id, default))).Status);
    }
    [Fact]
    public async Task UserIsolationAndUnstartedAnswerRulesAreEnforced()
    {
        var (_, session) = await Generate(); var item = session.Items[0];
        await Assert.ThrowsAsync<AppException>(() => Service.Answer("alice", session.Id, item.Id, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<AppException>(() => Service.Finish("alice", session.Id, default));
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service.Get("bob", session.Id, default))).Status);
        await Assert.ThrowsAsync<AppException>(() => Service.List("bob", contest.Id, default));
        await Assert.ThrowsAsync<AppException>(() => Service.Start("bob", session.Id, default));
        await Assert.ThrowsAsync<AppException>(() => Service.Finish("bob", session.Id, default));
        await Assert.ThrowsAsync<AppException>(() => Service.Analyze("bob", contest.Id, default));
    }
    [Fact]
    public async Task ServerExpiresSimulationAndPreventsLateAnswers()
    {
        var (_, session) = await Generate(Plan() with { DurationMinutes = 1 });
        await Service.Start("alice", session.Id, default);
        await db.Sessions.Where(s => s.Id == session.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.StartedAt, DateTimeOffset.UtcNow.AddMinutes(-2)));
        var item = session.Items[0];
        await Assert.ThrowsAsync<AppException>(() => Service.Answer("alice", session.Id, item.Id, QuestionSnapshot.Parse(item.Snapshot).CorrectAlternativeId, default));
        var result = await Service.Get("alice", session.Id, default);
        Assert.NotNull(result.FinishedAt); Assert.Equal(0, result.Result!.Score); Assert.Equal(3, result.Result.Unanswered);
    }
    [Fact]
    public void WeightedScoreIncludesUnansweredAndDifferentSectionWeights()
    {
        var plan = new SimulationPlan(3, 0, [new("Português", 2, 1, []), new("Direito", 1, 3, [])]);
        var result = SimulationService.Score(plan, [new() { Position = 0, IsCorrect = true, SelectedAlternativeId = Guid.NewGuid() },
            new() { Position = 1 }, new() { Position = 2, IsCorrect = true, SelectedAlternativeId = Guid.NewGuid() }]);
        Assert.Equal(80, result.Score); Assert.Equal(4, result.Earned); Assert.Equal(5, result.Maximum); Assert.Equal(1, result.Unanswered);
        Assert.Contains("Priorize", result.Sections[0].Feedback); Assert.Contains("Mantenha", result.Sections[1].Feedback);
    }
    [Theory]
    [InlineData(0, 1, 2)][InlineData(3, 0, 3)][InlineData(301, 1, 301)][InlineData(4, 1, 3)]
    public async Task InvalidDistributionOrWeightsAreRejected(int total, int weight, int sectionCount)
    {
        var plan = Plan() with { TotalQuestions = total, Sections = [new("Matemática", sectionCount, weight, [topic.Id])] };
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Service.Generate("alice", new(contest.Id, plan), default))).Status);
        Assert.Empty(await db.Jobs.ToListAsync());
    }
    [Fact]
    public async Task TopicsCannotCrossContestBoundaries()
    {
        var other = new ExamNotice { UserId = "alice", Sha256 = "another" }; db.Notices.Add(other); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => Service.Generate("alice", new(other.Id, Plan()), default));
    }
    [Fact]
    public async Task ExtractionKeepsUnknownDistributionEditableAndRejectsUnverifiedEvidence()
    {
        ai.ExtractedPlan = new(20, 90, [new("Matemática", 20, 2, [Guid.NewGuid()], 1, "Texto que não existe no PDF")], "Conferir pesos.");
        var job = await Service.Analyze("alice", contest.Id, default);
        await Service.Process(job, default);
        var plan = JsonSerializer.Deserialize<SimulationPlan>(JsonDocument.Parse(job.Result!).RootElement.GetProperty("plan"), JsonSerializerOptions.Web)!;
        Assert.Equal(0, plan.Sections[0].Count); Assert.Equal(0, plan.Sections[0].Weight);
        Assert.Equal(topic.Id, Assert.Single(plan.Sections[0].TopicIds));
        Assert.Contains("Sem trecho literal", plan.Sections[0].Evidence);
        await Assert.ThrowsAsync<AppException>(() => Service.Generate("alice", new(contest.Id, plan), default));
    }
    [Fact]
    public async Task FailedReviewKeepsSuccessfulPartsAndRetryOnlyFailedParts()
    {
        var parent = await Service.Generate("alice", new(contest.Id, Plan(6)), default);
        var children = await db.Jobs.Where(j => j.ParentJobId == parent.Id).OrderBy(j => j.Label).ToListAsync();
        await Service.Process(children[0], default); children[0].Status = JobStatus.Completed; children[0].Attempts = 1;
        ai.Reject = true;
        await Assert.ThrowsAsync<AppException>(() => Service.Process(children[1], default));
        children[1].Status = JobStatus.Failed; children[1].Attempts = 1;
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default, Service);
        Assert.Equal(JobStatus.Partial, parent.Status); Assert.Empty(await Service.List("alice", contest.Id, default));
        var saved = children[0].Result;
        await Jobs.Retry("alice", parent.Id, default);
        Assert.Equal(saved, children[0].Result); Assert.Equal(JobStatus.Completed, children[0].Status); Assert.Equal(JobStatus.Queued, children[1].Status);
        ai.Reject = false; await Service.Process(children[1], default); children[1].Status = JobStatus.Completed;
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default, Service);
        Assert.Single(await Service.List("alice", contest.Id, default));
        await JobWorker.RefreshBatches(db, default, Service); Assert.Single(await db.Sessions.ToListAsync());
    }
    [Fact]
    public async Task RepeatedQuestionsAcrossPartsAreRejectedBeforePublishing()
    {
        var parent = await Service.Generate("alice", new(contest.Id, Plan(6)), default);
        var children = await db.Jobs.Where(j => j.ParentJobId == parent.Id).ToListAsync();
        foreach (var child in children) { await Service.Process(child, default); child.Status = JobStatus.Completed; }
        var first = JsonSerializer.Deserialize<SimulationPartResult>(children[0].Result!, JsonSerializerOptions.Web)!;
        var second = JsonSerializer.Deserialize<SimulationPartResult>(children[1].Result!, JsonSerializerOptions.Web)!;
        second.Questions[0] = second.Questions[0] with { Statement = first.Questions[0].Statement };
        children[1].Result = JsonSerializer.Serialize(second, JsonSerializerOptions.Web);
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default, Service);
        Assert.Equal(JobStatus.Processing, parent.Status); Assert.Empty(await db.Sessions.ToListAsync());
        Assert.Contains(children, c => c.Status == JobStatus.Queued && c.Checkpoint is not null);
    }
    [Fact]
    public async Task NewResearchBatchGetsASlotBeforeAnOlderGenerationBatchIsExhausted()
    {
        var old = DateTimeOffset.UtcNow.AddHours(-12);
        var generation = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateAllTopics, Status = JobStatus.Processing, CreatedAt = old };
        var research = new BackgroundJob { UserId = "alice", Kind = JobKind.ResearchContest, Status = JobStatus.Processing };
        db.Jobs.AddRange(generation, research);
        var running = new BackgroundJob { UserId = "alice", ParentJobId = generation.Id, Kind = JobKind.GenerateQuestions,
            Status = JobStatus.Processing, Attempts = 1, CreatedAt = old, UpdatedAt = DateTimeOffset.UtcNow };
        db.Jobs.Add(running);
        for (var i = 0; i < 100; i++) db.Jobs.Add(new BackgroundJob { UserId = "alice", ParentJobId = generation.Id,
            Kind = JobKind.GenerateQuestions, CreatedAt = old.AddSeconds(i) });
        var search = new BackgroundJob { UserId = "alice", ParentJobId = research.Id, Kind = JobKind.SearchSources };
        db.Jobs.Add(search); await db.SaveChangesAsync();
        var candidates = await JobWorker.CandidateIds(db, default);
        Assert.Equal(search.Id, candidates[0]); Assert.DoesNotContain(running.Id, candidates);
        Assert.True(await JobWorker.TryClaim(db, candidates[0], Guid.NewGuid(), default));
        await db.Entry(running).ReloadAsync(); Assert.Equal(JobStatus.Processing, running.Status);
        Assert.Equal(100, await db.Jobs.CountAsync(j => j.ParentJobId == generation.Id && j.Status == JobStatus.Queued));
        await JobWorker.RefreshBatches(db, default, Service);
        using var progress = JsonDocument.Parse(research.Result!);
        Assert.Equal(0, progress.RootElement.GetProperty("queued").GetInt32());
        Assert.Equal(1, progress.RootElement.GetProperty("running").GetInt32());
    }
    [Fact]
    public async Task SingleWorkerAlternatesBatchesByLatestActivityAndPreservesOrderWithinABatch()
    {
        var old = DateTimeOffset.UtcNow.AddHours(-2);
        var generation = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateAllTopics, Status = JobStatus.Processing };
        var research = new BackgroundJob { UserId = "alice", Kind = JobKind.ResearchContest, Status = JobStatus.Processing };
        db.Jobs.AddRange(generation, research);
        var first = new BackgroundJob { UserId = "alice", ParentJobId = generation.Id, Kind = JobKind.GenerateQuestions, CreatedAt = old };
        var second = new BackgroundJob { UserId = "alice", ParentJobId = generation.Id, Kind = JobKind.GenerateQuestions, CreatedAt = old.AddMinutes(1) };
        var completed = new BackgroundJob { UserId = "alice", ParentJobId = generation.Id, Kind = JobKind.GenerateQuestions,
            Status = JobStatus.Completed, Attempts = 1, CreatedAt = old, UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        var search = new BackgroundJob { UserId = "alice", ParentJobId = research.Id, Kind = JobKind.SearchSources };
        db.Jobs.AddRange(first, second, completed, search); await db.SaveChangesAsync();
        Assert.Equal(search.Id, (await JobWorker.CandidateIds(db, default))[0]);
        search.Status = JobStatus.Completed; search.Attempts = 1; search.UpdatedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var candidates = await JobWorker.CandidateIds(db, default);
        Assert.Equal(new[] { first.Id, second.Id }, candidates);
    }
    [Fact]
    public async Task WorkerCandidatesExcludeBatchParentsAndFinishedOrFailedTasks()
    {
        db.Jobs.AddRange(new BackgroundJob { UserId = "alice", Kind = JobKind.ResearchContest },
            new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateAllTopics },
            new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateSimulation },
            new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, Status = JobStatus.Failed },
            new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, Status = JobStatus.Completed });
        var standalone = new BackgroundJob { UserId = "bob", Kind = JobKind.AnalyzeNotice };
        db.Jobs.Add(standalone); await db.SaveChangesAsync();
        Assert.Equal(standalone.Id, Assert.Single(await JobWorker.CandidateIds(db, default)));
    }
    [Fact]
    public async Task WorkerShutdownRequeuesOnlyItsCurrentLeaseAndPreservesCheckpointAndAttempts()
    {
        var lease = Guid.NewGuid();
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateQuestions, Status = JobStatus.Processing,
            LeaseId = lease, Attempts = 4, Checkpoint = "{\"Processed\":3}", Result = "{\"accepted\":3}" };
        db.Jobs.Add(job); await db.SaveChangesAsync();
        Assert.False(await JobWorker.RequeueInterrupted(db, job.Id, Guid.NewGuid(), default));
        Assert.True(await JobWorker.RequeueInterrupted(db, job.Id, lease, default));
        await db.Entry(job).ReloadAsync();
        Assert.Equal(JobStatus.Queued, job.Status); Assert.Null(job.LeaseId);
        Assert.Equal(4, job.Attempts); Assert.Equal("{\"Processed\":3}", job.Checkpoint); Assert.Equal("{\"accepted\":3}", job.Result);
        Assert.False(await JobWorker.RequeueInterrupted(db, job.Id, lease, default));
        var parent = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateSimulation, Status = JobStatus.Processing, LeaseId = lease };
        db.Jobs.Add(parent); await db.SaveChangesAsync();
        Assert.False(await JobWorker.RequeueInterrupted(db, parent.Id, lease, default));
    }
    [Fact]
    public async Task UsageLimitInsideHttp200StopsOnlyQueuedSiblingsWithoutDiscardingProgress()
    {
        var parent = new BackgroundJob { UserId = "alice", Kind = JobKind.ResearchContest, Status = JobStatus.Processing };
        var other = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateAllTopics, Status = JobStatus.Processing };
        db.Jobs.AddRange(parent, other);
        var failed = new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Kind = JobKind.SearchSources,
            Status = JobStatus.Failed, Attempts = 1, Result = "{\"imported\":3,\"sources\":[{\"url\":\"https://example.org/proof.pdf\"}],\"errorDetails\":{\"code\":\"subscription_sharing_usage_limit_exceeded\"}}" };
        var pending = new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Kind = JobKind.SearchSources, Checkpoint = "{\"Rounds\":1}" };
        var running = new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Kind = JobKind.SearchSources, Status = JobStatus.Processing };
        var done = new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Kind = JobKind.SearchSources, Status = JobStatus.Completed };
        var unrelated = new BackgroundJob { UserId = "alice", ParentJobId = other.Id, Kind = JobKind.GenerateQuestions };
        db.Jobs.AddRange(failed, pending, running, done, unrelated); await db.SaveChangesAsync();
        var error = new AppException(502, "Limite de uso atingido.", new("ChatGPT", "fixture", 200,
            "subscription_sharing_usage_limit_exceeded", null, null, null, "Limite fixture."));
        Assert.Equal(1, await JobWorker.FailQueuedSiblings(db, failed, error, default));
        await db.Entry(pending).ReloadAsync();
        Assert.Equal(JobStatus.Failed, pending.Status); Assert.Equal(0, pending.Attempts);
        Assert.Equal("{\"Rounds\":1}", pending.Checkpoint);
        Assert.Equal("subscription_sharing_usage_limit_exceeded", JsonDocument.Parse(pending.Result!).RootElement.GetProperty("errorDetails").GetProperty("code").GetString());
        Assert.False(JsonDocument.Parse(pending.Result!).RootElement.TryGetProperty("imported", out _));
        Assert.False(JsonDocument.Parse(pending.Result!).RootElement.TryGetProperty("sources", out _));
        Assert.Contains("antes desta chamada", pending.Error);
        await db.Entry(running).ReloadAsync(); await db.Entry(done).ReloadAsync(); await db.Entry(unrelated).ReloadAsync();
        Assert.Equal(JobStatus.Processing, running.Status); Assert.Equal(JobStatus.Completed, done.Status); Assert.Equal(JobStatus.Queued, unrelated.Status);
    }
    [Theory]
    [InlineData(200, "subscription_sharing_usage_limit_exceeded", true)]
    [InlineData(200, "credit_balance_exhausted", true)]
    [InlineData(400, "insufficient_quota", true)]
    [InlineData(429, "rate_limit_exceeded", true)]
    [InlineData(200, "invalid_response", false)]
    public void BatchBlockingUsesProviderCodeEvenWhenTheHttpStreamWasAccepted(int status, string code, bool blocked) =>
        Assert.Equal(blocked, JobWorker.BlocksBatch(new(502, "Fixture", new("ChatGPT", "fixture", status, code, null, null, null, null))));
    [Fact]
    public async Task OnlyOneWorkerCanClaimTaskAndOldLeaseCannotCommit()
    {
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateQuestions }; db.Jobs.Add(job); await db.SaveChangesAsync();
        using var workerA = Context(); using var workerB = Context();
        var claim = await Task.WhenAll(JobWorker.TryClaim(workerA, job.Id, Guid.NewGuid(), default), JobWorker.TryClaim(workerB, job.Id, Guid.NewGuid(), default));
        Assert.Single(claim, x => x);
        var old = await workerA.Jobs.SingleAsync(j => j.Id == job.Id);
        await workerB.Jobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, JobStatus.Queued).SetProperty(j => j.LeaseId, (Guid?)null));
        Assert.True(await JobWorker.TryClaim(workerB, job.Id, Guid.NewGuid(), default));
        old.Status = JobStatus.Completed; old.Result = "{}";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => workerA.SaveChangesAsync());
    }
    [Fact]
    public async Task GeneratedQuestionsResumeFromCheckpointWithoutRegeneratingOrDuplicating()
    {
        var jobs = Jobs;
        var workflows = new AiWorkflows(new NoticeRepository(db), new StudyRepository(db), db, ai,
            new TopicService(new TopicRepository(db), db, new NoticeRepository(db)),
            new QuestionService(new QuestionRepository(db), new TopicRepository(db), db), jobs, new Files(), new Pdf());
        var job = await workflows.RequestGeneration("alice", new(topic.Id, contest.Board, 3, contest.Id), default);
        job.Status = JobStatus.Processing;
        ai.FailReviewAt = 1;
        await Assert.ThrowsAsync<AppException>(() => workflows.Process(job, default));
        Assert.Equal(0, await db.Questions.CountAsync()); Assert.NotNull(job.Checkpoint);
        ai.FailReviewAt = 0;
        ai.Model = "another-review-model";
        await workflows.Process(job, default);
        Assert.Equal(3, await db.Questions.CountAsync()); Assert.Equal(1, ai.GenerationCalls);
        Assert.All(await db.Questions.ToListAsync(), q => Assert.Equal("fixture-model", q.Model));
        Assert.All(await db.Questions.ToListAsync(), q =>
        {
            Assert.NotNull(q.Rationale);
            Assert.Equal("prompt:questions-v5-batch-review", q.SourceReference);
        });
    }
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("curta")]
    public async Task GeneratedQuestionWithoutUsableExplanationIsNotPublished(string? rationale)
    {
        var workflows = new AiWorkflows(new NoticeRepository(db), new StudyRepository(db), db, ai,
            new TopicService(new TopicRepository(db), db, new NoticeRepository(db)),
            new QuestionService(new QuestionRepository(db), new TopicRepository(db), db), Jobs, new Files(), new Pdf());
        var job = await workflows.RequestGeneration("alice", new(topic.Id, contest.Board, 1, contest.Id), default);
        var batch = new GeneratedBatch([new("Questão sintética sem explicação utilizável.", ["A", "B"], 1, rationale!)]);
        job.Checkpoint = JsonSerializer.Serialize(new GenerationCheckpoint(batch, 0, 0));
        await workflows.Process(job, default);
        Assert.DoesNotContain(await db.Questions.ToListAsync(), q => q.Statement == batch.Questions[0].Statement);
        Assert.All(await db.Questions.ToListAsync(), q => Assert.True(q.Rationale!.Length >= 10));
        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(1, JsonSerializer.Deserialize<GenerationCheckpoint>(job.Checkpoint!)!.Accepted);
    }
    [Fact]
    public async Task EveryClickCreatesNewCompleteProofAndPreservesPendingAndFinishedHistory()
    {
        var first = await Generate();
        var second = await Generate();
        Assert.NotEqual(first.Parent.Id, second.Parent.Id); Assert.NotEqual(first.Session.Id, second.Session.Id);
        var firstQuestions = first.Session.Items.Select(i => QuestionSnapshot.Parse(i.Snapshot)).ToArray();
        var secondQuestions = second.Session.Items.Select(i => QuestionSnapshot.Parse(i.Snapshot)).ToArray();
        Assert.Equal(3, secondQuestions.Length);
        Assert.DoesNotContain(secondQuestions, q => firstQuestions.Any(previous => previous.Statement == q.Statement));
        Assert.DoesNotContain(secondQuestions, q => firstQuestions.Any(previous => previous.Alternatives.Select(a => a.Text).SequenceEqual(q.Alternatives.Select(a => a.Text))));
        var pending = await Service.List("alice", contest.Id, default);
        Assert.Equal(2, pending.Count); Assert.All(pending, s => Assert.Equal("Pending", s.Status));
        await Service.Start("alice", first.Session.Id, default); await Service.Finish("alice", first.Session.Id, default);
        var history = await Service.List("alice", contest.Id, default);
        Assert.Contains(history, s => s.Id == first.Session.Id && s.Status == "Finished");
        Assert.Contains(history, s => s.Id == second.Session.Id && s.Status == "Pending");
        Assert.Equal(Plan().TotalQuestions, (await Service.Template("alice", contest.Id, default))!.TotalQuestions);
        await Assert.ThrowsAsync<AppException>(() => Service.Template("bob", contest.Id, default));
    }
    [Fact]
    public async Task OneClickWithoutPlanExtractsNoticeAndBuildsFullProofThenReusesOnlyDistribution()
    {
        ai.ExtractedPlan = Plan() with { Sections = [new("Matemática", 3, 2, [], 1, new string('a', 120))] };
        var first = await Service.Generate("alice", new(contest.Id), default);
        Assert.Equal(JobKind.PrepareSimulation, first.Kind);
        first.Status = JobStatus.Processing;
        await Service.Process(first, default); await db.SaveChangesAsync();
        Assert.Equal(JobKind.GenerateSimulation, first.Kind); Assert.Equal(JobStatus.Processing, first.Status);
        var completed = await Complete(first);
        Assert.Equal(3, completed.Session.Items.Count);
        var second = await Service.Generate("alice", new(contest.Id), default);
        Assert.Equal(JobKind.GenerateSimulation, second.Kind); Assert.NotEqual(first.Id, second.Id);
        await Complete(second);
        Assert.Equal(2, (await Service.List("alice", contest.Id, default)).Count);
    }
    [Fact]
    public async Task MultipleClicksQueueSeparateProofsWithoutReusingOrApplyingThreeJobLimit()
    {
        var ids = new HashSet<Guid>();
        for (var i = 0; i < 8; i++) ids.Add((await Service.Generate("alice", new(contest.Id, Plan()), default)).Id);
        Assert.Equal(8, ids.Count);
        Assert.Equal(8, await db.Jobs.CountAsync(j => j.Kind == JobKind.GenerateSimulation));
        Assert.Equal(0, await new JobRepository(db).CountActiveAsync("alice", default));
    }
    [Fact]
    public async Task AutomaticGenerationReportsMissingNoticeDataWithoutPublishingInventedProof()
    {
        ai.ExtractedPlan = Plan() with { Sections = [new("Matemática", 3, 0, [], 1, new string('a', 120))] };
        var job = await Service.Generate("alice", new(contest.Id), default);
        await Service.Process(job, default); await db.SaveChangesAsync();
        Assert.Equal(JobStatus.Failed, job.Status); Assert.Contains("complete os dados", job.Error);
        Assert.Equal(JsonValueKind.Object, JsonDocument.Parse(job.Result!).RootElement.GetProperty("plan").ValueKind);
        Assert.Empty(await Service.List("alice", contest.Id, default));
        Assert.Empty(await db.Jobs.Where(j => j.ParentJobId == job.Id).ToListAsync());
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task NewGenerationRejectsRepeatedStatementsOrAnswerSetsFromPastProofs(bool answersOnly)
    {
        await Generate();
        ai.RepeatPrevious = true; ai.RepeatAnswersOnly = answersOnly;
        var parent = await Service.Generate("alice", new(contest.Id, Plan()), default);
        var child = await db.Jobs.SingleAsync(j => j.ParentJobId == parent.Id);
        var error = await Assert.ThrowsAsync<AppException>(() => Service.Process(child, default));
        Assert.Equal(422, error.Status);
        Assert.Single(await Service.List("alice", contest.Id, default));
        Assert.True(ai.PreviousContextCount > 0);
    }
    [Fact]
    public async Task ConcurrentProofsAreRecheckedAtPublicationAndDuplicatesAreRegenerated()
    {
        var first = await Service.Generate("alice", new(contest.Id, Plan()), default);
        var second = await Service.Generate("alice", new(contest.Id, Plan()), default);
        var firstChild = await db.Jobs.SingleAsync(j => j.ParentJobId == first.Id);
        var secondChild = await db.Jobs.SingleAsync(j => j.ParentJobId == second.Id);
        await Service.Process(firstChild, default); firstChild.Status = JobStatus.Completed; firstChild.Attempts = 1;
        // Both workers finished before either proof was published; the second copied the first's answers.
        secondChild.Result = firstChild.Result; secondChild.Status = JobStatus.Completed; secondChild.Attempts = 1;
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default, Service);
        Assert.Single(await db.Sessions.ToListAsync());
        var retry = await db.Jobs.SingleAsync(j => j.Status == JobStatus.Queued && j.Kind == JobKind.GenerateSimulationPart);
        Assert.NotNull(retry.Checkpoint);
        await Service.Process(retry, default); retry.Status = JobStatus.Completed; retry.Attempts = 2;
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default, Service);
        Assert.Equal(2, (await Service.List("alice", contest.Id, default)).Count);
    }
    [Fact]
    public async Task HistoryKeepsAllProofsBeyondFiftyAndExpiresTimedProofs()
    {
        var plan = JsonSerializer.Serialize(Plan());
        for (var i = 0; i < 55; i++) db.Sessions.Add(new StudySession { UserId = "alice", ContestId = contest.Id, SimulationPlan = plan });
        await db.SaveChangesAsync();
        Assert.Equal(55, (await Service.List("alice", contest.Id, default)).Count);
        var timed = await db.Sessions.FirstAsync(); timed.StartedAt = DateTimeOffset.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();
        Assert.Contains(await Service.List("alice", contest.Id, default), s => s.Id == timed.Id && s.Status == "Finished");
    }
    private sealed class FakeAi : IAiClient
    {
        public bool Reject { get; set; }
        public SimulationPlan? ExtractedPlan { get; set; }
        public int Calls { get; private set; }
        public int GenerationCalls { get; private set; }
        public int FailReviewAt { get; set; }
        public bool RepeatPrevious { get; set; }
        public bool RepeatAnswersOnly { get; set; }
        public int PreviousContextCount { get; private set; }
        private GeneratedBatch? lastBatch;
        private int reviews;
        public bool Configured => true; public string Model { get; set; } = "fixture-model"; public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false, IReadOnlyCollection<string>? searchDomains = null)
        {
            Calls++;
            if (typeof(T) == typeof(SimulationPlan)) return Task.FromResult((T)(object)ExtractedPlan!);
            if (typeof(T) == typeof(GenerationBatchReview))
            {
                reviews++;
                if (FailReviewAt == reviews) throw new AppException(503, "Interrupção sintética");
                var dataJson = JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web);
                return Task.FromResult((T)(object)new GenerationBatchReview(dataJson.GetProperty("questions").EnumerateArray()
                    .Select(q => new GenerationReviewItem(q.GetProperty("index").GetInt32(), !Reject, 1, Reject ? "other" : "approved")).ToArray()));
            }
            if (typeof(T) == typeof(ValidationResult))
            {
                reviews++;
                if (FailReviewAt == reviews) throw new AppException(503, "Interrupção sintética");
                return Task.FromResult((T)(object)new ValidationResult(!Reject, 1, "Revisão fixture"));
            }
            GenerationCalls++;
            var json = JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web);
            PreviousContextCount = json.TryGetProperty("previousQuestions", out var context) ? context.GetArrayLength() : 0;
            var count = json.GetProperty("count").GetInt32();
            var offset = json.TryGetProperty("offset", out var value) ? value.GetInt32() : 0;
            if (RepeatPrevious && lastBatch is not null)
                return Task.FromResult((T)(object)new GeneratedBatch(lastBatch.Questions.Select(q => RepeatAnswersOnly ? q with { Statement = q.Statement + " novo cenário" } : q).ToArray()));
            var variant = json.TryGetProperty("examId", out var exam) ? exam.ToString() : "treino";
            lastBatch = new(Enumerable.Range(offset, count).Select(n =>
                new GeneratedQuestion($"Questão sintética {variant} número {n}: escolha a opção de teste.",
                    [$"Opção A {variant}-{n}", $"Opção B {variant}-{n}", $"Opção C {variant}-{n}", $"Opção D {variant}-{n}"], 1, "Explicação fixture: a alternativa B é o resultado sintético esperado.")).ToArray());
            return Task.FromResult((T)(object)lastBatch);
        }
    }
    private sealed class Files : INoticeFileStorage
    {
        public Task<Stream> OpenReadAsync(string path, CancellationToken ct) => Task.FromResult<Stream>(new MemoryStream());
        public Task SaveAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string path, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Pdf : IPdfTextExtractor
    {
        public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream stream, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PdfPageText>>([new(1, new string('a', 120))]);
    }
}
