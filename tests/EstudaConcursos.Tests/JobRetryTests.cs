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

public sealed class JobRetryTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private StudyDbContext Context() => new(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection)
        .ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>().Options);
    private static JobService Service(StudyDbContext context) => new(new JobRepository(context), context, new ConfiguredAi());
    public async Task InitializeAsync()
    {
        await connection.OpenAsync(); db = Context(); await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice" }, new User { Id = "bob", UserName = "bob" });
        await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    private static BackgroundJob Failed(JobKind kind, Guid? parent = null) => new() { UserId = "alice", Kind = kind,
        ParentJobId = parent, Status = JobStatus.Failed, Attempts = 7, LeaseId = Guid.NewGuid(), Error = "Falha sintética",
        Result = "{\"errorDetails\":{\"code\":\"fixture\"}}", Checkpoint = "{\"fixture\":true}" };

    [Theory]
    [InlineData(JobKind.AnalyzeNotice)][InlineData(JobKind.GenerateQuestions)][InlineData(JobKind.SearchSources)]
    [InlineData(JobKind.PrepareSimulation)][InlineData(JobKind.GenerateSimulationPart)]
    public async Task ManualRetryAlwaysRequeuesFailedTaskAndPreservesProgressAndAttemptCount(JobKind kind)
    {
        var job = Failed(kind); var lease = job.LeaseId; db.Jobs.Add(job); await db.SaveChangesAsync();
        var result = await Service(db).Retry("alice", job.Id, default);
        Assert.Equal(JobStatus.Queued, result.Status); Assert.Equal(7, result.Attempts);
        Assert.Null(result.Error); Assert.Null(result.Result); Assert.Equal("{\"fixture\":true}", job.Checkpoint);
        Assert.NotEqual(lease, job.LeaseId);
        Assert.True(await JobWorker.TryClaim(db, job.Id, Guid.NewGuid(), default));
        Assert.False(await JobWorker.TryClaim(db, job.Id, Guid.NewGuid(), default));
        Assert.Equal(8, (await db.Jobs.AsNoTracking().SingleAsync()).Attempts);
        Assert.Single(await db.Jobs.ToListAsync());
    }
    [Theory]
    [InlineData(JobKind.GenerateAllTopics)][InlineData(JobKind.ResearchContest)][InlineData(JobKind.GenerateSimulation)]
    public async Task RetryBatchWhileProcessingOnlyRequeuesFailuresEvenAfterAutomaticLimit(JobKind kind)
    {
        var parent = new BackgroundJob { UserId = "alice", Kind = kind, Status = JobStatus.Processing, LeaseId = Guid.NewGuid() };
        var failed = Failed(JobKind.GenerateQuestions, parent.Id);
        var complete = new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Status = JobStatus.Completed, Result = "{\"accepted\":5}", Attempts = 2 };
        var running = new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Status = JobStatus.Processing, LeaseId = Guid.NewGuid(), Attempts = 1 };
        var runningLease = running.LeaseId;
        db.Jobs.AddRange(parent, failed, complete, running); await db.SaveChangesAsync();
        var result = await Service(db).Retry("alice", parent.Id, default);
        Assert.Equal(JobStatus.Processing, result.Status); Assert.Equal(JobStatus.Queued, failed.Status); Assert.Equal(7, failed.Attempts);
        Assert.Equal(JobStatus.Completed, complete.Status); Assert.Equal("{\"accepted\":5}", complete.Result); Assert.Equal(2, complete.Attempts);
        Assert.Equal(JobStatus.Processing, running.Status); Assert.Equal(runningLease, running.LeaseId);
        Assert.Equal(0, result.Result!["failed"]!.GetValue<int>()); Assert.Equal(1, result.Result["processed"]!.GetValue<int>());
        Assert.Equal(4, await db.Jobs.CountAsync());
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service(db).Retry("alice", parent.Id, default))).Status);
    }
    [Fact]
    public async Task RetryingIndividualFailureUpdatesItsParentWithoutChangingOtherFailures()
    {
        var parent = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateSimulation, Status = JobStatus.Partial };
        var first = Failed(JobKind.GenerateSimulationPart, parent.Id); var second = Failed(JobKind.GenerateSimulationPart, parent.Id);
        db.Jobs.AddRange(parent, first, second); await db.SaveChangesAsync();
        await Service(db).Retry("alice", first.Id, default);
        Assert.Equal(JobStatus.Queued, first.Status); Assert.Equal(JobStatus.Failed, second.Status);
        Assert.Equal(JobStatus.Processing, parent.Status);
        using var progress = JsonDocument.Parse(parent.Result!);
        Assert.Equal(1, progress.RootElement.GetProperty("failed").GetInt32());
    }
    [Fact]
    public async Task RetryIsPrivateAndDoesNotAcceptQueuedRunningOrCompletedTasks()
    {
        var failed = Failed(JobKind.AnalyzeNotice); db.Jobs.Add(failed); await db.SaveChangesAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service(db).Retry("bob", failed.Id, default))).Status);
        foreach (var status in new[] { JobStatus.Queued, JobStatus.Processing, JobStatus.Completed })
        {
            failed.Status = status; await db.SaveChangesAsync();
            Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service(db).Retry("alice", failed.Id, default))).Status);
            Assert.Equal(status, failed.Status);
        }
    }
    [Fact]
    public async Task ConcurrentManualRetriesCannotCommitTheSameOldFailureTwice()
    {
        var job = Failed(JobKind.AnalyzeNotice); db.Jobs.Add(job); await db.SaveChangesAsync();
        using var first = Context(); using var second = Context();
        await second.Jobs.SingleAsync(j => j.Id == job.Id);
        await Service(first).Retry("alice", job.Id, default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Service(second).Retry("alice", job.Id, default));
        var persisted = await db.Jobs.AsNoTracking().SingleAsync();
        Assert.Equal(JobStatus.Queued, persisted.Status); Assert.Equal(7, persisted.Attempts);
    }
    [Fact]
    public async Task PauseAndResumeSearchPreserveCheckpointAndFenceTheOldWorker()
    {
        var job = Failed(JobKind.SearchSources); job.Status = JobStatus.Processing; db.Jobs.Add(job); await db.SaveChangesAsync();
        var firstLease = job.LeaseId;
        using var worker = Context(); var stale = await worker.Jobs.SingleAsync(j => j.Id == job.Id);
        var paused = await Service(db).Pause("alice", job.Id, default);
        Assert.Equal(JobStatus.Paused, paused.Status); Assert.NotEqual(firstLease, job.LeaseId);
        Assert.Equal(7, job.Attempts); Assert.Equal("{\"fixture\":true}", job.Checkpoint);
        Assert.False(await JobWorker.TryClaim(db, job.Id, Guid.NewGuid(), default));
        stale.Result = "{\"late\":true}";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => worker.SaveChangesAsync());
        var pauseLease = job.LeaseId;
        Assert.Equal(JobStatus.Paused, (await Service(db).Pause("alice", job.Id, default)).Status);
        Assert.Equal(pauseLease, job.LeaseId);
        Assert.Equal(JobStatus.Queued, (await Service(db).Resume("alice", job.Id, default)).Status);
        Assert.NotEqual(pauseLease, job.LeaseId); Assert.Equal("{\"fixture\":true}", job.Checkpoint); Assert.Equal(7, job.Attempts);
        Assert.True(await JobWorker.TryClaim(db, job.Id, Guid.NewGuid(), default));
        Assert.Equal(8, (await db.Jobs.AsNoTracking().SingleAsync()).Attempts);
    }
    [Fact]
    public async Task PausingBatchOnlyChangesPendingPartsAndResumingOnlyRequeuesPausedParts()
    {
        var parent = new BackgroundJob { UserId = "alice", Kind = JobKind.ResearchContest, Status = JobStatus.Processing };
        var statuses = new[] { JobStatus.Queued, JobStatus.Processing, JobStatus.Paused, JobStatus.Failed,
            JobStatus.Completed, JobStatus.Partial, JobStatus.Cancelled };
        var children = statuses.Select(s => new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Kind = JobKind.SearchSources,
            Status = s, Attempts = 2, LeaseId = Guid.NewGuid(), Checkpoint = "{\"Rounds\":1}" }).ToArray();
        db.Jobs.Add(parent); db.Jobs.AddRange(children); await db.SaveChangesAsync();
        var completeLease = children[4].LeaseId;
        var paused = await Service(db).Pause("alice", parent.Id, default);
        Assert.Equal(JobStatus.Paused, paused.Status); Assert.Equal(3, paused.Result!["paused"]!.GetValue<int>());
        Assert.All(children.Take(3), child => Assert.Equal(JobStatus.Paused, child.Status));
        Assert.Equal(JobStatus.Failed, children[3].Status); Assert.Equal(completeLease, children[4].LeaseId);
        Assert.Equal(JobStatus.Partial, children[5].Status); Assert.Equal(JobStatus.Cancelled, children[6].Status);
        await JobWorker.RefreshBatches(db, default); Assert.Equal(JobStatus.Paused, parent.Status);
        await Assert.ThrowsAsync<AppException>(() => Service(db).Retry("alice", parent.Id, default));
        await Assert.ThrowsAsync<AppException>(() => Service(db).Retry("alice", children[3].Id, default));
        var resumed = await Service(db).Resume("alice", parent.Id, default);
        Assert.Equal(JobStatus.Processing, resumed.Status); Assert.Equal(3, resumed.Result!["queued"]!.GetValue<int>());
        Assert.All(children.Take(3), child => Assert.Equal(JobStatus.Queued, child.Status));
        Assert.Equal(JobStatus.Failed, children[3].Status); Assert.Equal(JobStatus.Cancelled, children[6].Status);
        Assert.All(children, child => { Assert.Equal(2, child.Attempts); Assert.Equal("{\"Rounds\":1}", child.Checkpoint); });
    }
    [Fact]
    public async Task CancellingBatchPreservesFinishedPartsAndCannotBeResumedOrRetried()
    {
        var parent = new BackgroundJob { UserId = "alice", Kind = JobKind.ResearchContest, Status = JobStatus.Partial };
        var statuses = new[] { JobStatus.Completed, JobStatus.Partial, JobStatus.Failed, JobStatus.Paused, JobStatus.Queued, JobStatus.Processing };
        var children = statuses.Select(s => new BackgroundJob { UserId = "alice", ParentJobId = parent.Id, Kind = JobKind.SearchSources,
            Status = s, Result = "{\"imported\":3}", Checkpoint = "{\"Rounds\":1}", LeaseId = Guid.NewGuid(), Attempts = 2 }).ToArray();
        db.Jobs.Add(parent); db.Jobs.AddRange(children); await db.SaveChangesAsync();
        var result = await Service(db).Cancel("alice", parent.Id, default);
        Assert.Equal(JobStatus.Cancelled, result.Status); Assert.Equal(4, result.Result!["cancelled"]!.GetValue<int>());
        Assert.Equal(JobStatus.Completed, children[0].Status); Assert.Equal(JobStatus.Partial, children[1].Status);
        Assert.Equal("{\"imported\":3}", children[0].Result); Assert.Equal("{\"imported\":3}", children[1].Result);
        Assert.All(children.Skip(2), child => Assert.Equal(JobStatus.Cancelled, child.Status));
        Assert.Equal(7, await db.Jobs.CountAsync());
        Assert.Equal(JobStatus.Cancelled, (await Service(db).Cancel("alice", parent.Id, default)).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service(db).Resume("alice", parent.Id, default))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service(db).Retry("alice", parent.Id, default))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service(db).Retry("alice", children[2].Id, default))).Status);
        await JobWorker.RefreshBatches(db, default); Assert.Equal(JobStatus.Cancelled, parent.Status);
    }
    [Fact]
    public async Task IndividualSearchControlRefreshesTheParentAndCannotBypassPausedBatch()
    {
        var parent = new BackgroundJob { UserId = "alice", Kind = JobKind.ResearchContest, Status = JobStatus.Processing };
        var first = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ParentJobId = parent.Id };
        var second = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ParentJobId = parent.Id };
        db.Jobs.AddRange(parent, first, second); await db.SaveChangesAsync();
        await Service(db).Pause("alice", first.Id, default);
        Assert.Equal(JobStatus.Processing, parent.Status); Assert.Equal(JobStatus.Queued, second.Status);
        using (var stats = JsonDocument.Parse(parent.Result!)) Assert.Equal(1, stats.RootElement.GetProperty("paused").GetInt32());
        await Service(db).Resume("alice", first.Id, default); Assert.Equal(JobStatus.Queued, first.Status);
        await Service(db).Pause("alice", parent.Id, default);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service(db).Resume("alice", first.Id, default))).Status);
        await Service(db).Cancel("alice", first.Id, default);
        Assert.Equal(JobStatus.Cancelled, first.Status); Assert.Equal(JobStatus.Paused, second.Status); Assert.Equal(JobStatus.Paused, parent.Status);
        await Service(db).Resume("alice", parent.Id, default);
        Assert.Equal(JobStatus.Queued, second.Status); Assert.Equal(JobStatus.Cancelled, first.Status);
    }
    [Fact]
    public async Task SearchControlsArePrivateRestrictedToSearchAndDoNotRequireAiToStop()
    {
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources };
        var generation = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateQuestions };
        db.Jobs.AddRange(job, generation); await db.SaveChangesAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service(db).Pause("bob", job.Id, default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service(db).Resume("bob", job.Id, default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service(db).Cancel("bob", job.Id, default))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Service(db).Pause("alice", generation.Id, default))).Status);
        var disconnected = new JobService(new JobRepository(db), db, new ConfiguredAi(false));
        Assert.Equal(JobStatus.Paused, (await disconnected.Pause("alice", job.Id, default)).Status);
        Assert.Equal(503, (await Assert.ThrowsAsync<AppException>(() => disconnected.Resume("alice", job.Id, default))).Status);
        Assert.Equal(JobStatus.Cancelled, (await disconnected.Cancel("alice", job.Id, default)).Status);
    }
    [Theory]
    [InlineData(JobStatus.Completed)][InlineData(JobStatus.Partial)][InlineData(JobStatus.Failed)]
    public async Task CompletedWorkerFencesAStalePauseRequest(JobStatus status)
    {
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, Status = JobStatus.Processing, LeaseId = Guid.NewGuid() };
        db.Jobs.Add(job); await db.SaveChangesAsync();
        using var request = Context(); await request.Jobs.SingleAsync(j => j.Id == job.Id);
        using (var worker = Context())
        {
            var latest = await worker.Jobs.SingleAsync(j => j.Id == job.Id); latest.Status = status;
            await worker.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Service(request).Pause("alice", job.Id, default));
        Assert.Equal(status, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
    }
    [Fact]
    public async Task PausingRollsBackAnyLateQuestionPublicationAndCancellationPreservesExistingQuestions()
    {
        var topic = new Topic { UserId = "alice", Name = "Fixture", NormalizedName = "FIXTURE" };
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, Status = JobStatus.Processing, LeaseId = Guid.NewGuid() };
        db.Topics.Add(topic); db.Jobs.Add(job); await db.SaveChangesAsync();
        using (var worker = Context())
        {
            var stale = await worker.Jobs.SingleAsync(j => j.Id == job.Id);
            await new QuestionService(new QuestionRepository(worker), new TopicRepository(worker), worker).Save("alice",
                "Questão sintética de teste com dois valores?", ["Um", "Dois"], 0, [topic.Id], QuestionOrigin.PreviousExam,
                "Fixture", "Prova fixture", "", 2025, "https://example.org/proof", "questão 1", null, null, default, commit: false);
            stale.Checkpoint = "{\"Rounds\":2}";
            await Service(db).Pause("alice", job.Id, default);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => worker.SaveChangesAsync());
        }
        Assert.Empty(await db.Questions.ToListAsync());
        await new QuestionService(new QuestionRepository(db), new TopicRepository(db), db).Save("alice",
            "Questão salva antes de cancelar a busca?", ["Sim", "Não"], 0, [topic.Id], QuestionOrigin.PreviousExam,
            "Fixture", "Prova fixture", "", 2025, "https://example.org/proof", "questão 2", null, null, default);
        await Service(db).Cancel("alice", job.Id, default);
        Assert.Single(await db.Questions.ToListAsync());
        Assert.DoesNotContain("fixture\":true", JsonSerializer.Serialize(await Service(db).Get("alice", job.Id, default)));
    }
    [Fact]
    public async Task ConcurrentResumeCannotUndoCancellation()
    {
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, Status = JobStatus.Paused, LeaseId = Guid.NewGuid() };
        db.Jobs.Add(job); await db.SaveChangesAsync();
        using var resume = Context(); await resume.Jobs.SingleAsync(j => j.Id == job.Id);
        await Service(db).Cancel("alice", job.Id, default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Service(resume).Resume("alice", job.Id, default));
        Assert.Equal(JobStatus.Cancelled, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
        Assert.False(await JobWorker.TryClaim(db, job.Id, Guid.NewGuid(), default));
    }
    [Fact]
    public async Task PausedResearchBlocksDuplicateBatchAndCancellationReleasesTheContest()
    {
        var contest = new ExamNotice { UserId = "alice", Sha256 = "fixture-control" };
        var parent = new BackgroundJob { UserId = "alice", ContestId = contest.Id, Kind = JobKind.ResearchContest, Status = JobStatus.Paused };
        var child = new BackgroundJob { UserId = "alice", ContestId = contest.Id, Kind = JobKind.SearchSources, ParentJobId = parent.Id, Status = JobStatus.Paused };
        db.Notices.Add(contest); db.Jobs.AddRange(parent, child); await db.SaveChangesAsync();
        var parts = new[] { (JobKind.SearchSources, (object)new SearchInput(Guid.NewGuid(), "VUNESP", contest.Id), "Tema") };
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service(db).Batch("alice", contest.Id, JobKind.ResearchContest, parts, default))).Status);
        await Service(db).Cancel("alice", parent.Id, default);
        Assert.NotEqual(parent.Id, (await Service(db).Batch("alice", contest.Id, JobKind.ResearchContest, parts, default)).Id);
    }
    [Fact]
    public async Task OldFailuresAndActiveTasksRemainVisibleBeyondTwentyRecentCompletedTasks()
    {
        var failed = Failed(JobKind.AnalyzeNotice); failed.CreatedAt = DateTimeOffset.UtcNow.AddDays(-10);
        var active = new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateSimulation, CreatedAt = DateTimeOffset.UtcNow.AddDays(-9) };
        db.Jobs.AddRange(failed, active);
        for (var i = 0; i < 25; i++) db.Jobs.Add(new BackgroundJob { UserId = "alice", Status = JobStatus.Completed });
        db.Jobs.Add(new BackgroundJob { UserId = "bob", Status = JobStatus.Failed });
        await db.SaveChangesAsync();
        var list = await Service(db).List("alice", default);
        Assert.Equal(22, list.Count); Assert.Contains(list, j => j.Id == failed.Id); Assert.Contains(list, j => j.Id == active.Id);
        Assert.DoesNotContain(list, j => j.Id != failed.Id && j.Status == JobStatus.Failed);
    }
    private sealed class ConfiguredAi(bool configured = true) : IAiClient
    {
        public bool Configured => configured; public string Model => "fixture"; public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false,
            IReadOnlyCollection<string>? searchDomains = null) => throw new InvalidOperationException("Retry must only enqueue, never call AI synchronously.");
    }
}
