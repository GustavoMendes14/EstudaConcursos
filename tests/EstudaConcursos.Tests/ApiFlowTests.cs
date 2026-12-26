using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class ApiFlowTests
{
    [Fact]
    public async Task CalendarEndpointsEnforceAuthenticationCsrfOwnershipAndPersistManualDates()
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>())));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/calendar")).StatusCode);
        await Register(alice, "calendar-owner@example.invalid");
        var owner = (await Body(await alice.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var contest = new ExamNotice { UserId = owner, Title = "Agenda de teste" };
        using (var scope = app.Services.CreateScope()) { var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>(); db.Notices.Add(contest); await db.SaveChangesAsync(); }
        var url = "/api/calendar/" + contest.Id;
        var input = new CalendarUpdateInput(0, [new(Guid.Empty, "Prova", "Exam", new(2027, 1, 17), null)]);
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PutAsJsonAsync(url, input)).StatusCode);
        await Csrf(alice);
        Assert.Equal(HttpStatusCode.OK, (await alice.PutAsJsonAsync(url, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PutAsJsonAsync(url, input)).StatusCode);
        var listed = await Body(await alice.GetAsync("/api/calendar"));
        Assert.Equal("2027-01-17", listed[0].GetProperty("events")[0].GetProperty("startsOn").GetString());
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "calendar-other@example.invalid");
        Assert.Equal(0, (await Body(await bob.GetAsync("/api/calendar"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PutAsJsonAsync(url, input)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(url + "/extract", null)).StatusCode);
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task GenerationHttpAcceptsTwentyPerTopicAndRejectsTwentyOneWithOwnershipAndCsrf(bool allTopics)
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Configure<AiOptions>(o => { o.Provider = "ApiKey"; o.ApiKey = "synthetic-key"; o.Model = "fixture"; });
            services.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
        }));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.PostAsJsonAsync("/api/questions/generate", new { count = 20 })).StatusCode);
        await Register(alice, "generation-owner@example.invalid");
        var owner = (await Body(await alice.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var contest = new ExamNotice { UserId = owner, Board = "VUNESP", Role = "Cargo de teste", Title = "Teste" };
        var topic = new Topic { UserId = owner, ContestId = contest.Id, Name = "Matemática", NormalizedName = "MATEMATICA" };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>(); db.Notices.Add(contest); db.Topics.Add(topic); await db.SaveChangesAsync();
        }
        var input = new { topicId = allTopics ? Guid.Empty : topic.Id, contestId = contest.Id, allTopics, count = 20, board = "ignorada" };
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync("/api/questions/generate", input)).StatusCode);
        await Csrf(alice);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync("/api/questions/generate", new { input.topicId, input.contestId, input.allTopics, input.board, count = 21 })).StatusCode);
        var response = await alice.PostAsJsonAsync("/api/questions/generate", input);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var task = await db.Jobs.SingleAsync(j => j.Kind == JobKind.GenerateQuestions);
            Assert.Equal(20, JsonSerializer.Deserialize<GenerateInput>(task.Payload)!.Count);
            Assert.Equal(contest.Id, task.ContestId);
        }
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "generation-other@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync("/api/questions/generate", input)).StatusCode);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    [InlineData("  Prefeitura — Guarda Municipal 2026  ", "Prefeitura — Guarda Municipal 2026")]
    public async Task NoticeUploadPersistsOptionalNameAndPreservesItOnDuplicateUpload(string? title, string expected)
    {
        var files = new UploadFiles();
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Configure<AiOptions>(o => { o.Provider = "ApiKey"; o.ApiKey = "synthetic-key"; o.Model = "fixture"; });
            services.Replace(ServiceDescriptor.Singleton<INoticeFileStorage>(files));
            services.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
        }));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        using (var input = NoticeUpload(title))
            Assert.Equal(HttpStatusCode.Unauthorized, (await alice.PostAsync("/api/notices", input)).StatusCode);
        await Register(alice, "notice-owner@example.invalid");
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        using (var input = NoticeUpload(title))
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync("/api/notices", input)).StatusCode);
        await Csrf(alice);
        using (var input = NoticeUpload(new string('x', 301)))
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync("/api/notices", input)).StatusCode);
        Assert.Empty(files.Contents);
        using (var input = NoticeUpload(title))
            Assert.Equal(HttpStatusCode.Accepted, (await alice.PostAsync("/api/notices", input)).StatusCode);
        using (var input = NoticeUpload(null))
            Assert.Equal(HttpStatusCode.Accepted, (await alice.PostAsync("/api/notices", input)).StatusCode);
        var listed = await Body(await alice.GetAsync("/api/notices"));
        Assert.Equal(1, listed.GetArrayLength());
        Assert.Equal(expected, listed[0].GetProperty("title").GetString());
        Assert.Equal("edital-original.pdf", listed[0].GetProperty("fileName").GetString());
        Assert.Single(files.Contents);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            Assert.Equal(expected, (await db.Notices.SingleAsync()).Title);
            Assert.Equal(1, await db.Jobs.CountAsync());
        }
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "notice-other@example.invalid");
        Assert.Equal(0, (await Body(await bob.GetAsync("/api/notices"))).GetArrayLength());
    }

    private static MultipartFormDataContent NoticeUpload(string? title)
    {
        var input = new MultipartFormDataContent();
        input.Add(new ByteArrayContent("%PDF-synthetic-upload"u8.ToArray()), "file", "edital-original.pdf");
        input.Add(new StringContent("false"), "researchAfterAnalysis");
        if (title is not null) input.Add(new StringContent(title), "title");
        return input;
    }

    private sealed class UploadFiles : INoticeFileStorage
    {
        public Dictionary<string, byte[]> Contents { get; } = [];
        public Task SaveAsync(string storageName, ReadOnlyMemory<byte> contents, CancellationToken ct)
        { Contents.Add(storageName, contents.ToArray()); return Task.CompletedTask; }
        public Task<Stream> OpenReadAsync(string storageName, CancellationToken ct) =>
            Task.FromResult<Stream>(new MemoryStream(Contents[storageName]));
        public Task DeleteAsync(string storageName, CancellationToken ct)
        { Contents.Remove(storageName); return Task.CompletedTask; }
    }

    [Fact]
    public async Task TopicGuideHttpFlowRequiresAuthCsrfAndOwnershipAndPersistsWorkerOutput()
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiClient>(); services.AddSingleton<IAiClient>(new TopicGuideTests.GuideAi());
            services.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
        }));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/topic-guides")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.PostAsJsonAsync("/api/topic-guides", new { topicId = Guid.NewGuid() })).StatusCode);
        await Register(alice, "guide-owner@example.invalid");
        var topic = await Body(await alice.PostAsJsonAsync("/api/topics", new { name = "Português", parentId = (Guid?)null }));
        var topicId = topic.GetProperty("id").GetGuid();
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync("/api/topic-guides", new { topicId })).StatusCode);
        await Csrf(alice);
        var queued = await Body(await alice.PostAsJsonAsync("/api/topic-guides", new { topicId }));
        Assert.Equal("GenerateTopicGuide", queued.GetProperty("kind").GetString());
        Assert.Equal("Queued", queued.GetProperty("status").GetString());
        var id = queued.GetProperty("id").GetGuid();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var job = await db.Jobs.SingleAsync(j => j.Id == id);
            await scope.ServiceProvider.GetRequiredService<AiWorkflows>().Process(job, default); await db.SaveChangesAsync();
        }
        var saved = await Body(await alice.GetAsync("/api/topic-guides"));
        Assert.Equal(topicId, saved[0].GetProperty("topicId").GetGuid());
        Assert.Equal(3, saved[0].GetProperty("content").GetProperty("sections").GetArrayLength());
        var publicJob = await Body(await alice.GetAsync("/api/jobs/" + id));
        Assert.False(publicJob.GetProperty("result").TryGetProperty("guide", out _));
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "guide-other@example.invalid");
        Assert.Equal(0, (await Body(await bob.GetAsync("/api/topic-guides"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync("/api/topic-guides", new { topicId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync("/api/jobs/" + id)).StatusCode);
    }
    [Fact]
    public async Task GuideBatchHttpRequiresOwnershipCsrfAndQueuesEveryContestTopic()
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAiClient>(); services.AddSingleton<IAiClient>(new TopicGuideTests.GuideAi());
            services.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
        }));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.PostAsJsonAsync("/api/topic-guides/batch", new { contestId = Guid.NewGuid() })).StatusCode);
        await Register(alice, "guide-batch-owner@example.invalid");
        var owner = (await Body(await alice.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var contest = new ExamNotice { UserId = owner, Title = "Fixture" };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>(); db.Notices.Add(contest);
            db.Topics.AddRange(new Topic { UserId = owner, ContestId = contest.Id, Name = "Português", NormalizedName = "PORTUGUES" },
                new Topic { UserId = owner, ContestId = contest.Id, Name = "Matemática", NormalizedName = "MATEMATICA" });
            await db.SaveChangesAsync();
        }
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync("/api/topic-guides/batch", new { contestId = contest.Id })).StatusCode);
        await Csrf(alice);
        var batch = await Body(await alice.PostAsJsonAsync("/api/topic-guides/batch", new { contestId = contest.Id }));
        Assert.Equal("GenerateTopicGuides", batch.GetProperty("kind").GetString());
        Assert.Equal(2, batch.GetProperty("result").GetProperty("total").GetInt32());
        var jobId = batch.GetProperty("id").GetGuid();
        var repeated = await Body(await alice.PostAsJsonAsync("/api/topic-guides/batch", new { contestId = contest.Id }));
        Assert.Equal(jobId, repeated.GetProperty("id").GetGuid());
        var details = await Body(await alice.GetAsync("/api/jobs/" + jobId));
        Assert.Equal(2, details.GetProperty("children").GetArrayLength());
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "guide-batch-other@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync("/api/topic-guides/batch", new { contestId = contest.Id })).StatusCode);
    }
    [Fact]
    public async Task SearchPauseResumeAndCancelRequireOwnershipAndCsrfAndPreservePrivateProgress()
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Configure<AiOptions>(o => { o.Provider = "ApiKey"; o.ApiKey = "synthetic-key"; o.Model = "fixture"; });
            services.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
        }));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        foreach (var action in new[] { "pause", "resume", "cancel" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await alice.PostAsync($"/api/jobs/{Guid.NewGuid()}/{action}", null)).StatusCode);
        await Register(alice, "control-owner@example.invalid");
        var owner = (await Body(await alice.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var batch = new BackgroundJob { UserId = owner, Kind = JobKind.ResearchContest, Status = JobStatus.Processing };
        var child = new BackgroundJob { UserId = owner, ParentJobId = batch.Id, Kind = JobKind.SearchSources,
            Status = JobStatus.Processing, LeaseId = Guid.NewGuid(), Attempts = 2, Checkpoint = "{\"privateFixtureAnswer\":1}" };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>(); db.Jobs.AddRange(batch, child); await db.SaveChangesAsync();
        }
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "control-other@example.invalid");
        foreach (var action in new[] { "pause", "resume", "cancel" })
            Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/jobs/{batch.Id}/{action}", null)).StatusCode);
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        foreach (var action in new[] { "pause", "resume", "cancel" })
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync($"/api/jobs/{batch.Id}/{action}", null)).StatusCode);
        await Csrf(alice);
        Assert.Equal("Paused", (await Body(await alice.PostAsync($"/api/jobs/{batch.Id}/pause", null))).GetProperty("status").GetString());
        var paused = await Body(await alice.GetAsync($"/api/jobs/{batch.Id}"));
        Assert.Equal("Paused", paused.GetProperty("children")[0].GetProperty("status").GetString());
        Assert.DoesNotContain("privateFixtureAnswer", paused.GetRawText());
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync($"/api/jobs/{child.Id}/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync($"/api/jobs/{batch.Id}/retry", null)).StatusCode);
        Assert.Equal("Processing", (await Body(await alice.PostAsync($"/api/jobs/{batch.Id}/resume", null))).GetProperty("status").GetString());
        var resumed = await Body(await alice.GetAsync($"/api/jobs/{batch.Id}"));
        Assert.Equal("Queued", resumed.GetProperty("children")[0].GetProperty("status").GetString());
        Assert.Equal("Cancelled", (await Body(await alice.PostAsync($"/api/jobs/{batch.Id}/cancel", null))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync($"/api/jobs/{batch.Id}/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync($"/api/jobs/{batch.Id}/retry", null)).StatusCode);
        using var check = app.Services.CreateScope();
        var saved = await check.ServiceProvider.GetRequiredService<StudyDbContext>().Jobs.SingleAsync(j => j.Id == child.Id);
        Assert.Equal(JobStatus.Cancelled, saved.Status); Assert.Equal(2, saved.Attempts); Assert.Contains("privateFixtureAnswer", saved.Checkpoint);
    }
    [Theory]
    [InlineData(true)][InlineData(false)]
    public async Task TopicResearchHttpAcceptsBoardFilterValidatesMinimumAndRequiresOwnershipAndCsrf(bool allTopics)
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Configure<AiOptions>(options => { options.Provider = "ApiKey"; options.ApiKey = "synthetic-key"; options.Model = "fixture-model"; });
            services.ConfigureDbContext<StudyDbContext>(options => options.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
        }));
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/questions/research", new { allTopics = true })).StatusCode);
        await Register(client, "research-owner@example.invalid");
        var owner = (await Body(await client.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var contest = new ExamNotice { UserId = owner, Board = "Banca Fixture", SourceDomains = "example.org" };
        var topic = new Topic { UserId = owner, ContestId = contest.Id, Name = "Matemática", NormalizedName = "MATEMÁTICA" };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>(); db.Notices.Add(contest);
            db.Topics.AddRange(topic,
                new Topic { UserId = owner, ContestId = contest.Id, Name = "Português", NormalizedName = "PORTUGUÊS" });
            await db.SaveChangesAsync();
        }
        var input = new { topicId = allTopics ? Guid.Empty : topic.Id, board = "ignorada", contestId = contest.Id, allTopics, count = 10, boardFilter = "VUNESP" };
        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/questions/research", input)).StatusCode);
        await Csrf(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/questions/research", new { input.topicId, input.board, input.contestId, input.allTopics, count = 9 })).StatusCode);
        var response = await client.PostAsJsonAsync("/api/questions/research", input);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var batch = await Body(response); Assert.Equal(allTopics ? "ResearchContest" : "SearchSources", batch.GetProperty("kind").GetString());
        var details = await Body(await client.GetAsync("/api/jobs/" + batch.GetProperty("id").GetGuid()));
        Assert.Equal(allTopics ? 2 : 0, details.GetProperty("children").GetArrayLength()); Assert.DoesNotContain("correctIndex", details.GetRawText());
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            Assert.All(await db.Jobs.Where(j => j.Kind == JobKind.SearchSources).ToListAsync(),
                job => Assert.Equal("VUNESP", JsonSerializer.Deserialize<SearchInput>(job.Payload)!.Board));
            Assert.Equal("Banca Fixture", (await db.Notices.SingleAsync()).Board);
        }
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "research-other@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync("/api/questions/research", input)).StatusCode);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreparedExplanationIsPrivateUntilAnswerAndExtraExplanationCanBeRefreshed(bool correct)
    {
        var ai = new ExplanationAi();
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IAiClient>(ai))));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        await Register(alice, "explanation-alice@example.invalid");
        var owner = (await Body(await alice.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var topic = await Body(await alice.PostAsJsonAsync("/api/topics", new { name = "Fixture explicação" }));
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<QuestionService>().Save(owner, "Questão sintética HTTP: quanto é dois mais dois?",
                ["Três", "Quatro"], 1, [topic.GetProperty("id").GetGuid()], QuestionOrigin.AiGenerated,
                "Fixture", "", "", null, null, "prompt:fixture", "fake-model", "Dois mais dois é quatro. Três é uma unidade a menos.", default);
        var session = await Body(await alice.PostAsJsonAsync("/api/study/sessions", new { topicIds = new[] { topic.GetProperty("id").GetGuid() }, count = 1 }));
        var sessionId = session.GetProperty("id").GetGuid();
        var item = session.GetProperty("items")[0];
        var itemId = item.GetProperty("id").GetGuid();
        var explanationUrl = $"/api/study/sessions/{sessionId}/items/{itemId}/explanation";
        Assert.Equal(JsonValueKind.Null, item.GetProperty("preparedExplanation").ValueKind);
        Assert.DoesNotContain("uma unidade a menos", session.GetRawText());
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync(explanationUrl + "?regenerate=true", null)).StatusCode);
        var saved = await Body(await alice.PostAsJsonAsync($"/api/study/sessions/{sessionId}/items/{itemId}/answer", new
            { alternativeId = item.GetProperty("alternatives")[correct ? 1 : 0].GetProperty("id").GetGuid() }));
        Assert.Equal(correct, saved.GetProperty("isCorrect").GetBoolean());
        var prepared = saved.GetProperty("preparedExplanation").GetString();
        Assert.Contains("uma unidade a menos", prepared);
        Assert.Equal(0, ai.Calls);
        var extra = await Body(await alice.PostAsync(explanationUrl, null));
        Assert.Equal("Explicação extra fixture 1.", extra.GetProperty("explanation").GetString());
        Assert.Equal(prepared, ai.LastContext.GetProperty("preparedExplanation").GetString());
        await Body(await alice.PostAsync(explanationUrl, null));
        Assert.Equal(1, ai.Calls); // existing clients keep the cached behavior
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync(explanationUrl + "?regenerate=true", null)).StatusCode);
        await Csrf(alice);
        var refreshed = await Body(await alice.PostAsync(explanationUrl + "?regenerate=true", null));
        Assert.Equal("Explicação extra fixture 2.", refreshed.GetProperty("explanation").GetString());
        Assert.Equal("Explicação extra fixture 1.", ai.LastContext.GetProperty("previousExplanation").GetString());
        ai.Fail = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await alice.PostAsync(explanationUrl + "?regenerate=true", null)).StatusCode);
        var loaded = (await Body(await alice.GetAsync("/api/study/sessions/" + sessionId))).GetProperty("items")[0];
        Assert.Equal(prepared, loaded.GetProperty("preparedExplanation").GetString());
        Assert.Equal("Explicação extra fixture 2.", loaded.GetProperty("explanation").GetString());
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "explanation-bob@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(explanationUrl + "?regenerate=true", null)).StatusCode);
    }
    private sealed class ExplanationAi : IAiClient
    {
        public bool Configured => true;
        public string Model => "fake-model";
        public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public JsonElement LastContext { get; private set; }
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false,
            IReadOnlyCollection<string>? searchDomains = null)
        {
            Calls++;
            LastContext = JsonSerializer.SerializeToElement(data);
            if (Fail) throw new AppException(503, "Falha fixture na explicação extra.");
            return Task.FromResult((T)(object)new AiWorkflows.ExplanationResult($"Explicação extra fixture {Calls}."));
        }
    }
    [Fact]
    public async Task SimulationGenerateAcceptsPlanlessClickAndCreatesIndependentJobsOverHttp()
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Configure<AiOptions>(options => { options.Provider = "ApiKey"; options.ApiKey = "synthetic-key"; options.Model = "fixture-model"; });
            services.ConfigureDbContext<StudyDbContext>(options => options.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>());
        }));
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        await Register(client, "new-proofs@example.invalid");
        var owner = (await Body(await client.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var contest = new ExamNotice { UserId = owner };
        var topic = new Topic { UserId = owner, ContestId = contest.Id, Name = "Fixture", NormalizedName = "FIXTURE" };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>(); db.Notices.Add(contest); db.Topics.Add(topic); await db.SaveChangesAsync();
        }
        var automatic = await Body(await client.PostAsJsonAsync("/api/simulations", new { contestId = contest.Id }));
        Assert.Equal("PrepareSimulation", automatic.GetProperty("kind").GetString());
        var plan = new SimulationPlan(1, 0, [new("Fixture", 1, 1, [topic.Id])]);
        var first = await Body(await client.PostAsJsonAsync("/api/simulations", new { contestId = contest.Id, plan }));
        var second = await Body(await client.PostAsJsonAsync("/api/simulations", new { contestId = contest.Id, plan }));
        Assert.NotEqual(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
        var template = await Body(await client.GetAsync("/api/simulations/template?contestId=" + contest.Id));
        Assert.Equal(1, template.GetProperty("totalQuestions").GetInt32());
        using var scopeAfter = app.Services.CreateScope();
        var persisted = scopeAfter.ServiceProvider.GetRequiredService<StudyDbContext>();
        Assert.Equal(3, await persisted.Jobs.CountAsync(j => j.UserId == owner && j.ParentJobId == null));
        Assert.Equal(2, await persisted.Jobs.CountAsync(j => j.ParentJobId != null));
    }
    [Fact]
    public async Task SimulationHttpFlowRequiresCsrfKeepsAnswersPrivateAndReturnsFinalScore()
    {
        using var app = new ApiTestApplication();
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        await Register(alice, "simulation-alice@example.invalid");
        var owner = (await Body(await alice.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var choice = Guid.NewGuid(); var item = new StudyItem(); var session = new StudySession { UserId = owner };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var contest = new ExamNotice { UserId = owner }; db.Notices.Add(contest);
            var topic = new Topic { UserId = owner, ContestId = contest.Id, Name = "Fixture", NormalizedName = "FIXTURE" }; db.Topics.Add(topic);
            session.ContestId = contest.Id;
            session.SimulationPlan = JsonSerializer.Serialize(new SimulationPlan(1, 0, [new("Fixture", 1, 2, [topic.Id])]));
            item.StudySessionId = session.Id; item.QuestionId = Guid.NewGuid();
            item.Snapshot = new QuestionSnapshot(item.QuestionId, 1, "Questão HTTP sintética", QuestionOrigin.AiGenerated, "Fixture", "", "", null, null, null,
                choice, [new(choice, 0, "Correta"), new(Guid.NewGuid(), 1, "Incorreta")], [topic.Id], contest.Id, Rationale: "Justificativa fixture").Serialize();
            session.Items.Add(item); db.Sessions.Add(session); await db.SaveChangesAsync();
        }
        using var anonymous = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/simulations/" + session.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"/api/simulations/{session.Id}/retake", null)).StatusCode);
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync($"/api/simulations/{session.Id}/start", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync($"/api/simulations/{session.Id}/retake", null)).StatusCode);
        await Csrf(alice);
        var started = await Body(await alice.PostAsync($"/api/simulations/{session.Id}/start", null));
        Assert.Equal(JsonValueKind.Null, started.GetProperty("items")[0].GetProperty("correctAlternativeId").ValueKind);
        Assert.Equal(JsonValueKind.Null, started.GetProperty("items")[0].GetProperty("preparedExplanation").ValueKind);
        var answered = await Body(await alice.PostAsJsonAsync($"/api/simulations/{session.Id}/items/{item.Id}/answer", new { alternativeId = choice }));
        Assert.Equal(JsonValueKind.Null, answered.GetProperty("result").ValueKind);
        Assert.Equal(JsonValueKind.Null, answered.GetProperty("items")[0].GetProperty("isCorrect").ValueKind);
        Assert.Equal(JsonValueKind.Null, answered.GetProperty("items")[0].GetProperty("preparedExplanation").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.GetAsync("/api/study/sessions/" + session.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync($"/api/study/sessions/{session.Id}/items/{item.Id}/explanation", null)).StatusCode);
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "simulation-bob@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync("/api/simulations/" + session.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/simulations/{session.Id}/finish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/simulations/{session.Id}/retake", null)).StatusCode);
        var finished = await Body(await alice.PostAsync($"/api/simulations/{session.Id}/finish", null));
        Assert.Equal(100, finished.GetProperty("result").GetProperty("score").GetDecimal());
        var retake = await Body(await alice.PostAsync($"/api/simulations/{session.Id}/retake", null));
        Assert.NotEqual(session.Id, retake.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, retake.GetProperty("startedAt").ValueKind);
        Assert.Equal(0, retake.GetProperty("items").GetArrayLength());
        var restarted = await Body(await alice.PostAsync($"/api/simulations/{retake.GetProperty("id").GetGuid()}/start", null));
        Assert.Equal(JsonValueKind.Null, restarted.GetProperty("items")[0].GetProperty("selectedAlternativeId").ValueKind);
        Assert.Equal(JsonValueKind.Null, restarted.GetProperty("items")[0].GetProperty("correctAlternativeId").ValueKind);
        Assert.Equal(choice, finished.GetProperty("items")[0].GetProperty("correctAlternativeId").GetGuid());
        Assert.Equal("Justificativa fixture", finished.GetProperty("items")[0].GetProperty("explanation").GetString());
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
    [Fact]
    public async Task ProvisionedAdministratorCanLoginByUsernameAndEmailWhileRegistrationKeepsPasswordPolicy()
    {
        using var app = new ApiTestApplication();
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        string userId;
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            Assert.True((await roles.CreateAsync(new IdentityRole("Administrator"))).Succeeded);
            var user = new User { UserName = "fixture-operator", Email = "operator@example.invalid", DisplayName = "Fixture" };
            user.PasswordHash = users.PasswordHasher.HashPassword(user, "x7");
            Assert.True((await users.CreateAsync(user)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, "Administrator")).Succeeded);
            Assert.True(await users.IsInRoleAsync(user, "Administrator"));
            userId = user.Id;
        }
        await Csrf(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Fixture", email = "short-password@example.invalid", password = "x7"
        })).StatusCode);
        foreach (var login in new[] { "fixture-operator", "operator@example.invalid" })
        {
            await Csrf(client);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { email = login, password = "wrong" })).StatusCode);
            var account = await Body(await client.PostAsJsonAsync("/api/auth/login", new { email = login, password = "x7" }));
            Assert.Equal(userId, account.GetProperty("id").GetString());
            Assert.Equal(userId, (await Body(await client.GetAsync("/api/auth/me"))).GetProperty("id").GetString());
            await Csrf(client);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        }
    }
    [Fact]
    public async Task JobDiagnosticsArePersistedPrivateAndClearedOnRetry()
    {
        using var baseApp = new ApiTestApplication();
        using var app = baseApp.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Configure<AiOptions>(options => { options.ApiKey = "synthetic-test-key"; options.Model = "gpt-6.1-sol"; })));
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        await Register(alice, "diagnostic-alice@example.invalid");
        var userId = (await Body(await alice.GetAsync("/api/auth/me"))).GetProperty("id").GetString()!;
        var job = new BackgroundJob
        {
            UserId = userId, Kind = JobKind.AnalyzeNotice, Status = JobStatus.Failed, Attempts = 7, Error = "Os créditos da API acabaram.",
            Result = JsonSerializer.Serialize(new { errorDetails = new ProviderErrorDetails("OpenAI", "gpt-6.1-sol", 429, "credit_balance_exhausted", "insufficient_quota", null, "req_fixture", "No credits remaining.") }, JsonSerializerOptions.Web)
        };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
        }
        var saved = await Body(await alice.GetAsync($"/api/jobs/{job.Id}"));
        Assert.Equal("credit_balance_exhausted", saved.GetProperty("result").GetProperty("errorDetails").GetProperty("code").GetString());
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "diagnostic-bob@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/jobs/{job.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/jobs/{job.Id}/retry", null)).StatusCode);
        alice.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync($"/api/jobs/{job.Id}/retry", null)).StatusCode);
        await Csrf(alice);
        var retried = await Body(await alice.PostAsync($"/api/jobs/{job.Id}/retry", null));
        Assert.Equal("Queued", retried.GetProperty("status").GetString());
        Assert.Equal(7, retried.GetProperty("attempts").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync($"/api/jobs/{job.Id}/retry", null)).StatusCode);
        Assert.Equal(JsonValueKind.Null, retried.GetProperty("error").ValueKind);
        Assert.Equal(JsonValueKind.Null, retried.GetProperty("result").ValueKind);
        var after = await Body(await alice.GetAsync($"/api/jobs/{job.Id}"));
        Assert.Equal(JsonValueKind.Null, after.GetProperty("result").ValueKind);
    }
    [Fact]
    public async Task AuthenticatedWorkflowEnforcesCsrfOwnershipAndImmediateCorrection()
    {
        using var app = new ApiTestApplication();
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/topics")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync("/api/auth/register", new
        {
            displayName = "Teste",
            email = "csrf@example.invalid",
            password = "TesteLocal2026"
        })).StatusCode);
        await Register(alice, "alice@example.invalid");
        var topic = await Body(await alice.PostAsJsonAsync("/api/topics", new
        {
            name = "Raciocínio lógico",
            parentId = (Guid?)null
        }));
        var topicId = topic.GetProperty("id").GetGuid();
        await Body(await alice.PostAsJsonAsync("/api/questions/import", new
        {
            statement = "Questão sintética, somente em banco de teste: quanto é dois mais dois?",
            alternatives = new[] { "Três", "Quatro", "Cinco" },
            correctIndex = 1,
            topicIds = new[] { topicId },
            board = "Fixture",
            exam = "Somente teste",
            role = "",
            year = 2025,
            sourceUrl = "https://fixture.example.invalid/prova.pdf",
            sourceReference = "fixture-test-1",
            officialAnswerConfirmed = true
        }));
        var session = await Body(await alice.PostAsJsonAsync("/api/study/sessions", new
        {
            topicIds = new[] { topicId },
            origin = "PreviousExam",
            count = 10
        }));
        var sessionId = session.GetProperty("id").GetGuid();
        var item = session.GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, item.GetProperty("correctAlternativeId").ValueKind);
        Assert.Equal("PreviousExam", item.GetProperty("origin").GetString());
        var itemId = item.GetProperty("id").GetGuid();
        var choice = item.GetProperty("alternatives")[1].GetProperty("id").GetGuid();
        var answerUrl = $"/api/study/sessions/{sessionId}/items/{itemId}/answer";
        var answer = await Body(await alice.PostAsJsonAsync(answerUrl, new
        {
            alternativeId = choice
        }));
        Assert.True(answer.GetProperty("isCorrect").GetBoolean());
        Assert.Equal(choice, answer.GetProperty("correctAlternativeId").GetGuid());
        var repeated = await Body(await alice.PostAsJsonAsync(answerUrl, new
        {
            alternativeId = choice
        }));
        Assert.Equal(answer.GetProperty("answeredAt").GetString(), repeated.GetProperty("answeredAt").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsJsonAsync(answerUrl, new
        {
            alternativeId = item.GetProperty("alternatives")[0].GetProperty("id").GetGuid()
        })).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await alice.PostAsync($"/api/study/sessions/{sessionId}/items/{itemId}/explanation", null)).StatusCode);
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Register(bob, "bob@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/study/sessions/{sessionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync("/api/topics", new
        {
            name = "Tema indevido",
            parentId = topicId
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync(answerUrl, new
        {
            alternativeId = choice
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/topics")).StatusCode);
    }
}
