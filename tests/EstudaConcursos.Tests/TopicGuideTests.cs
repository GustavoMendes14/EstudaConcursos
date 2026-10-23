using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Json;
using Xunit;
namespace EstudaConcursos.Tests;

public sealed class TopicGuideTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private readonly GuideAi ai = new();
    private TopicService Topics => new(new TopicRepository(db), db, new NoticeRepository(db));
    private TopicGuideService Service => new(Topics, new JobRepository(db), new JobService(new JobRepository(db), db, ai), ai);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection)
            .ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>().Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice" }, new User { Id = "bob", UserName = "bob" });
        await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    [Fact]
    public async Task EmptyGlobalSourceListUsesInstitutionalDefaultsWithRealAdapterAndKeepsConfiguredSources()
    {
        var topic = await Topics.Create("alice", new("Português", null), default);
        foreach (var configured in new[] { Array.Empty<string>(), new[] { "example.test" } })
        {
            using var handler = new GuideHandler(); using var http = new HttpClient(handler);
            var adapter = new OpenAiClient(http, Options.Create(new AiOptions { Provider = "ApiKey", ApiKey = "synthetic-key", Model = "fixture-model", AllowedSourceDomains = configured }));
            var service = new TopicGuideService(Topics, new JobRepository(db), new JobService(new JobRepository(db), db, adapter), adapter);
            var job = await service.Request("alice", new(topic.Id), default); await service.Process(job, default); await db.SaveChangesAsync();
            var domains = handler.Body.GetProperty("tools")[0].GetProperty("filters").GetProperty("allowed_domains")
                .EnumerateArray().Select(x => x.GetString()).ToArray();
            Assert.Equal("required", handler.Body.GetProperty("tool_choice").GetString());
            if (configured.Length == 0) { Assert.Contains("gov.br", domains); Assert.Contains("edu.br", domains); }
            else Assert.Equal(configured, domains);
            Assert.Equal(JobStatus.Completed, job.Status);
        }
    }
    [Fact]
    public async Task BatchQueuesEachTopicOnceExcludesOtherContestsAndParentFromWorkersAndRetriesOnlyFailures()
    {
        var contest = new ExamNotice { UserId = "alice", Title = "Concurso" };
        var other = new ExamNotice { UserId = "alice", Title = "Outro", Sha256 = "other-fixture" }; db.Notices.AddRange(contest, other); await db.SaveChangesAsync();
        var first = await Topics.Create("alice", new("Português", null, contest.Id), default);
        var second = await Topics.Create("alice", new("Matemática", null, contest.Id), default);
        await Topics.Create("alice", new("Outro tema", null, other.Id), default);
        var batch = await Service.RequestAll("alice", new(contest.Id), default);
        Assert.Equal(JobKind.GenerateTopicGuides, batch.Kind);
        Assert.Equal(batch.Id, (await Service.RequestAll("alice", new(contest.Id), default)).Id);
        var children = await db.Jobs.Where(j => j.ParentJobId == batch.Id).ToListAsync();
        Assert.Equal(2, children.Count); Assert.All(children, c => { Assert.Equal(contest.Id, c.ContestId); Assert.Equal(JobKind.GenerateTopicGuide, c.Kind); });
        Assert.DoesNotContain(batch.Id, await JobWorker.CandidateIds(db, default));
        Assert.False(await JobWorker.TryClaim(db, batch.Id, Guid.NewGuid(), default));
        Assert.False(await JobWorker.RequeueInterrupted(db, batch.Id, Guid.NewGuid(), default));
        var success = children.Single(c => JsonSerializer.Deserialize<TopicGuideInput>(c.Payload)!.TopicId == first.Id);
        await Service.Process(success, default);
        var failure = children.Single(c => c.Id != success.Id); failure.Status = JobStatus.Failed; failure.Error = "Fixture";
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default);
        Assert.Equal(JobStatus.Partial, batch.Status); Assert.Equal(2, JsonDocument.Parse(batch.Result!).RootElement.GetProperty("processed").GetInt32());
        Assert.Single(await Service.List("alice", contest.Id, default));
        var jobs = new JobService(new JobRepository(db), db, ai); await jobs.Retry("alice", batch.Id, default);
        Assert.Equal(JobStatus.Completed, success.Status); Assert.Equal(JobStatus.Queued, failure.Status);
        Assert.Equal(batch.Id, (await Service.RequestAll("alice", new(contest.Id), default)).Id);
        Assert.Equal(failure.Id, (await Service.Request("alice", new(second.Id), default)).Id);
        await Service.Process(failure, default); await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default);
        Assert.Equal(JobStatus.Completed, batch.Status); Assert.Equal(2, (await Service.List("alice", contest.Id, default)).Count);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service.RequestAll("bob", new(contest.Id), default))).Status);
    }
    [Fact]
    public async Task BatchSkipsAlreadyRunningIndividualThemesAndRejectsEmptyOrForeignContests()
    {
        var contest = new ExamNotice { UserId = "alice" }; var empty = new ExamNotice { UserId = "alice", Sha256 = "empty-fixture" };
        db.Notices.AddRange(contest, empty); await db.SaveChangesAsync();
        var first = await Topics.Create("alice", new("Primeiro", null, contest.Id), default);
        var second = await Topics.Create("alice", new("Segundo", null, contest.Id), default);
        var individual = await Service.Request("alice", new(first.Id), default);
        var batch = await Service.RequestAll("alice", new(contest.Id), default);
        var child = await db.Jobs.SingleAsync(j => j.ParentJobId == batch.Id);
        Assert.Equal(second.Id, JsonSerializer.Deserialize<TopicGuideInput>(child.Payload)!.TopicId);
        Assert.Null(individual.ParentJobId); Assert.Equal(JobStatus.Queued, individual.Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Service.RequestAll("alice", new(empty.Id), default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service.RequestAll("alice", new(Guid.NewGuid()), default))).Status);
        db.Jobs.Add(new BackgroundJob { UserId = "alice", ContestId = contest.Id, Kind = JobKind.GenerateTopicGuides, Status = JobStatus.Processing });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
    [Fact]
    public async Task GuideUsesSearchPersistsMetadataAndRemainsAvailableWhileReplacementFails()
    {
        var topic = await Topics.Create("alice", new("Interpretação de textos", null), default);
        var job = await Service.Request("alice", new(topic.Id), default);
        Assert.Equal(job.Id, (await Service.Request("alice", new(topic.Id), default)).Id);
        Assert.Empty(await Service.List("alice", null, default));
        await Service.Process(job, default); await db.SaveChangesAsync();
        var material = Assert.Single(await Service.List("alice", null, default));
        Assert.True(ai.Search); Assert.Equal(JobKind.GenerateTopicGuide, job.Kind); Assert.Equal(topic.Name, job.Label);
        Assert.Equal("fixture-model", material.Model); Assert.Equal("prompt:topic-guide-v1", material.PromptVersion);
        Assert.Equal(3, material.Content.Sections.Length); Assert.Single(material.Content.Resources);
        var update = await Service.Request("alice", new(topic.Id), default);
        Assert.NotEqual(job.Id, update.Id); Assert.Equal(job.Id, Assert.Single(await Service.List("alice", null, default)).Id);
        update.Status = JobStatus.Failed; update.Error = "Falha sintética"; await db.SaveChangesAsync();
        for (var i = 0; i < 25; i++) db.Jobs.Add(new BackgroundJob { UserId = "alice", Kind = JobKind.GenerateQuestions, Status = JobStatus.Completed });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Equal(job.Id, Assert.Single(await Service.List("alice", null, default)).Id);
        var replacement = await Service.Request("alice", new(topic.Id), default);
        replacement.CreatedAt = job.CreatedAt.AddMinutes(1);
        await Service.Process(replacement, default); await db.SaveChangesAsync();
        Assert.Equal(replacement.Id, Assert.Single(await Service.List("alice", null, default)).Id);
        Assert.Equal(2, await db.Jobs.CountAsync(j => j.Kind == JobKind.GenerateTopicGuide && j.Status == JobStatus.Completed));
    }
    [Fact]
    public async Task GuideIsIsolatedByOwnerAndContestAndRequiresConfiguredAiOnlyForGeneration()
    {
        var contest = new ExamNotice { UserId = "alice", Title = "Fixture" }; db.Notices.Add(contest); await db.SaveChangesAsync();
        var topic = await Topics.Create("alice", new("Tema", null, contest.Id), default);
        var job = await Service.Request("alice", new(topic.Id), default); await Service.Process(job, default); await db.SaveChangesAsync();
        Assert.Empty(await Service.List("alice", null, default)); Assert.Single(await Service.List("alice", contest.Id, default));
        Assert.Empty(await Service.List("bob", null, default));
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service.Request("bob", new(topic.Id), default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Service.List("bob", contest.Id, default))).Status);
        ai.Configured = false;
        Assert.Single(await Service.List("alice", contest.Id, default));
        Assert.Equal(503, (await Assert.ThrowsAsync<AppException>(() => Service.Request("alice", new(topic.Id), default))).Status);
    }
    [Fact]
    public void IncompleteGuideIsRejectedAndUnsafeResourceLinksAreExcluded()
    {
        Assert.Throws<AppException>(() => TopicGuideService.Validate(Content() with { Sections = [] }));
        var source = Content().Resources[0];
        var content = Content() with { Resources = [source, source, source with { Url = "javascript:alert(1)" },
            source with { Url = "https://127.0.0.1/secret" }, source with { Url = "https://user:password@example.test/" },
            source with { Url = "http://example.test" }, source with { Url = "https://example.local" }] };
        Assert.Single(TopicGuideService.Validate(content).Resources);
    }
    public static TopicGuideContent Content() => new("Introdução didática sintética para estudar o assunto de concurso.",
        Enumerable.Range(1, 3).Select(i => new GuideSection("Conceito " + i,
            "Esta explicação sintética tem conteúdo suficiente para representar um conceito do tema.", "Exemplo prático sintético para o conceito.")).ToArray(),
        ["Primeiro ponto", "Segundo ponto", "Terceiro ponto"], ["Primeiro erro", "Segundo erro"],
        [new("Fonte sintética", "https://example.test/material", "Leitura complementar sintética.")]);
    public sealed class GuideAi : IAiClient
    {
        public bool Configured { get; set; } = true;
        public string Model => "fixture-model";
        public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public bool Search { get; private set; }
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false,
            IReadOnlyCollection<string>? searchDomains = null)
        { Search = search; return Task.FromResult((T)(object)Content()); }
    }
    private sealed class GuideHandler : HttpMessageHandler
    {
        public JsonElement Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)); Body = body.RootElement.Clone();
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { status = "completed",
                output = new[] { new { content = new[] { new { type = "output_text", text = JsonSerializer.Serialize(Content(), JsonSerializerOptions.Web) } } } } }) };
        }
    }
}
