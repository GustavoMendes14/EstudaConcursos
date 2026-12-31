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

public sealed class PerformanceReportingTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    // Reference local date in UTC-3 (-180 min) is 2026-12-26 (15:00Z = 12:00 BRT)
    private readonly MutableTimeProvider clock = new(new DateTimeOffset(2026, 12, 26, 15, 0, 0, TimeSpan.Zero));

    private TopicService CreateTopics() => new(new TopicRepository(db), db, new NoticeRepository(db));
    private QuestionService CreateQuestions() => new(new QuestionRepository(db), new TopicRepository(db), db);
    private StudyService CreateStudy() => new(new StudyRepository(db), new QuestionRepository(db), CreateTopics(), db, clock);
    private ReportingService CreateReporting() => new(new ReportingQueries(db), clock);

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

    private async Task<Question> CreateQuestion(string userId, Guid? contestId, Guid topicId, string label, QuestionOrigin origin) =>
        await CreateQuestions().Save(
            userId,
            $"Questão de desempenho {label}: indique a alternativa correta.",
            ["Alternativa A", "Alternativa B", "Alternativa C"],
            1,
            [topicId],
            origin,
            "VUNESP",
            "Concurso Teste",
            "Analista",
            2026,
            origin == QuestionOrigin.PreviousExam ? "https://www.vunesp.com.br/prova" : null,
            origin == QuestionOrigin.PreviousExam ? "Q1" : "prompt:test",
            origin == QuestionOrigin.AiGenerated ? "fake-model" : null,
            "Explicação preparada.",
            default,
            contestId);

    private async Task AddAnsweredAttempt(string userId, Guid? contestId, Question question, bool correct, DateTimeOffset answeredAt,
        bool isSimulation = false, List<Guid>? overrideSnapshotTopics = null)
    {
        var snapshot = QuestionSnapshot.From(question);
        if (overrideSnapshotTopics is not null)
            snapshot = snapshot with { TopicIds = overrideSnapshotTopics };

        var session = new StudySession
        {
            UserId = userId,
            ContestId = contestId,
            SimulationPlan = isSimulation ? "{}" : null,
            CreatedAt = answeredAt
        };
        var choice = correct ? question.CorrectAlternativeId : question.Alternatives.First(a => a.Id != question.CorrectAlternativeId).Id;
        session.Items.Add(new StudyItem
        {
            StudySessionId = session.Id,
            QuestionId = question.Id,
            Position = 0,
            Snapshot = snapshot.Serialize(),
            SelectedAlternativeId = choice,
            IsCorrect = correct,
            AnsweredAt = answeredAt
        });
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task PerformanceValidatesPeriodAndTimezoneAndGroupsByLocalCivilDate()
    {
        var contest = await CreateContest("alice", "Concurso Fuso");
        var topic = await CreateTopics().Create("alice", new("Português", null, contest.Id), default);
        var q1 = await CreateQuestion("alice", contest.Id, topic.Id, "LateNight", QuestionOrigin.AiGenerated);
        var q2 = await CreateQuestion("alice", contest.Id, topic.Id, "Old", QuestionOrigin.AiGenerated);

        // Review Focus #1: 2026-12-26T01:30:00Z = 2026-12-25 22:30 BRT (tzOffsetMinutes = -180)
        await AddAnsweredAttempt("alice", contest.Id, q1, true, new DateTimeOffset(2026, 12, 26, 1, 30, 0, TimeSpan.Zero));
        // 2026-12-20T02:00:00Z = 2026-12-19 23:00 BRT -> outside 7d window (Dec 20..26 in BRT), inside 30d
        await AddAnsweredAttempt("alice", contest.Id, q2, false, new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero));

        var reporting = CreateReporting();
        var badPeriod = await Assert.ThrowsAsync<AppException>(() => reporting.Performance("alice", "14d", null, -180, default, contest.Id));
        Assert.Equal(400, badPeriod.Status);
        var badTz = await Assert.ThrowsAsync<AppException>(() => reporting.Performance("alice", "7d", null, 900, default, contest.Id));
        Assert.Equal(400, badTz.Status);

        var week = await reporting.Performance("alice", "7d", null, -180, default, contest.Id);
        Assert.Equal("7d", week.Period);
        Assert.Equal(1, week.Summary.Answered);
        Assert.Equal(1, week.Summary.Correct);
        var point = Assert.Single(week.Timeline);
        Assert.Equal("2026-12-25", point.Date);
        Assert.Equal(100.0, point.Accuracy);
        // WrongNotebookCount reflects current contest-wide actionable state even when error happened outside 7d window
        Assert.Equal(1, week.Summary.WrongNotebookCount);

        var month = await reporting.Performance("alice", null, null, -180, default, contest.Id);
        Assert.Equal("30d", month.Period);
        Assert.Equal(2, month.Summary.Answered);
        Assert.Equal(["2026-12-19", "2026-12-25"], month.Timeline.Select(x => x.Date).ToArray());
    }

    [Fact]
    public async Task OriginFilterPreservesByOriginComparisonAndDirectTopicReviewCounts()
    {
        var contest = await CreateContest("alice", "Concurso Origem");
        var parent = await CreateTopics().Create("alice", new("Direito", null, contest.Id), default);
        var child = await CreateTopics().Create("alice", new("Constitucional", parent.Id, contest.Id), default);
        var qParent = await CreateQuestion("alice", contest.Id, parent.Id, "Pai", QuestionOrigin.AiGenerated);
        var qChildAi = await CreateQuestion("alice", contest.Id, child.Id, "Filho IA", QuestionOrigin.AiGenerated);
        var qChildPrev = await CreateQuestion("alice", contest.Id, child.Id, "Filho Prev", QuestionOrigin.PreviousExam);

        var now = clock.GetUtcNow();
        await AddAnsweredAttempt("alice", contest.Id, qParent, true, now.AddHours(-2));
        await AddAnsweredAttempt("alice", contest.Id, qChildAi, false, now.AddHours(-3));
        await AddAnsweredAttempt("alice", contest.Id, qChildPrev, true, now.AddHours(-1));
        // Simulation attempt must be ignored
        await AddAnsweredAttempt("alice", contest.Id, qParent, false, now.AddMinutes(-10), isSimulation: true);

        var reporting = CreateReporting();
        var aiOnly = await reporting.Performance("alice", "30d", QuestionOrigin.AiGenerated, 0, default, contest.Id);

        // Summary/Topics/Timeline respect origin filter (2 AI attempts: 1 correct, 1 wrong)
        Assert.Equal(2, aiOnly.Summary.Answered);
        Assert.Equal(1, aiOnly.Summary.Correct);
        Assert.Equal(1, aiOnly.Summary.Wrong);
        Assert.Equal(50.0, aiOnly.Summary.Accuracy);
        Assert.Equal(1, aiOnly.Summary.WrongNotebookCount);

        // ByOrigin ALWAYS reports both origins for the contest & period without zeroing PreviousExam
        Assert.Equal(2, aiOnly.Summary.ByOrigin.Count);
        var prevOrigin = aiOnly.Summary.ByOrigin.Single(x => x.Origin == QuestionOrigin.PreviousExam);
        var aiOrigin = aiOnly.Summary.ByOrigin.Single(x => x.Origin == QuestionOrigin.AiGenerated);
        Assert.Equal(1, prevOrigin.Answered);
        Assert.Equal(100.0, prevOrigin.Accuracy);
        Assert.Equal(2, aiOrigin.Answered);
        Assert.Equal(50.0, aiOrigin.Accuracy);

        // Weakest topic first (child 0% before parent 100%); direct-link review counts only (parent has 0 direct errors!)
        Assert.Equal(2, aiOnly.Topics.Count);
        Assert.Equal(child.Id, aiOnly.Topics[0].TopicId);
        Assert.Equal("Direito", aiOnly.Topics[0].ParentTopicName);
        Assert.Equal(0.0, aiOnly.Topics[0].Accuracy);
        Assert.Equal(1, aiOnly.Topics[0].WrongNotebookCount);
        Assert.Equal(parent.Id, aiOnly.Topics[1].TopicId);
        Assert.Null(aiOnly.Topics[1].ParentTopicName);
        Assert.Equal(100.0, aiOnly.Topics[1].Accuracy);
        Assert.Equal(0, aiOnly.Topics[1].WrongNotebookCount);
    }

    [Fact]
    public async Task HandlesUnavailableQuestionsDeletedSnapshotTopicsAndEmptyPeriodsGracefully()
    {
        var contest = await CreateContest("alice", "Concurso Edge");
        var topic = await CreateTopics().Create("alice", new("Informática", null, contest.Id), default);
        var qReported = await CreateQuestion("alice", contest.Id, topic.Id, "Reportada", QuestionOrigin.AiGenerated);
        var qActive = await CreateQuestion("alice", contest.Id, topic.Id, "Ativa", QuestionOrigin.AiGenerated);

        var oldDate = clock.GetUtcNow().AddDays(-40);
        // Review Focus #2: reported question answered wrong -> stays in past history, excluded from actionable counts
        await AddAnsweredAttempt("alice", contest.Id, qReported, false, clock.GetUtcNow().AddDays(-2));
        await CreateQuestions().Report("alice", qReported.Id, new("Erro no enunciado."), default);

        // Review Focus #3: snapshot referencing a topic ID that does not exist in contest
        await AddAnsweredAttempt("alice", contest.Id, qActive, false, oldDate, overrideSnapshotTopics: [Guid.NewGuid()]);

        var reporting = CreateReporting();
        var week = await reporting.Performance("alice", "7d", null, 0, default, contest.Id);
        Assert.Equal(1, week.Summary.Answered);
        Assert.Equal(1, week.Summary.Wrong);
        // qReported is unavailable (not counted), qActive is available and wrong from 40d ago (counted!)
        Assert.Equal(1, week.Summary.WrongNotebookCount);
        Assert.Equal(1, week.Summary.DueForReviewCount);
        var infoRow = Assert.Single(week.Topics);
        Assert.Equal(topic.Id, infoRow.TopicId);
        Assert.Equal(1, infoRow.Answered);
        Assert.Equal(1, infoRow.WrongNotebookCount); // qActive direct link

        var all = await reporting.Performance("alice", "all", null, 0, default, contest.Id);
        Assert.Equal(2, all.Summary.Answered); // includes missing-topic attempt without crashing
        Assert.Equal(2, all.Timeline.Count);

        // Review Focus #4: contest with zero attempts -> 0 accuracy, empty topics/timeline, 2 zeroed origins
        var emptyContest = await CreateContest("alice", "Concurso Vazio");
        var empty = await reporting.Performance("alice", "30d", null, 0, default, emptyContest.Id);
        Assert.Equal(0, empty.Summary.Answered);
        Assert.Equal(0.0, empty.Summary.Accuracy);
        Assert.Empty(empty.Topics);
        Assert.Empty(empty.Timeline);
        Assert.Equal(2, empty.Summary.ByOrigin.Count);
        Assert.All(empty.Summary.ByOrigin, o => Assert.Equal(0, o.Answered));
    }

    [Fact]
    public async Task DashboardIncludesActionableCountsAndTopFiveWeakestTopicsAndHttpEnforcesIsolation()
    {
        using var app = new ApiTestApplication();
        using var factory = app.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.ConfigureDbContext<StudyDbContext>(o => o.ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>())));
        using var alice = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var bob = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();

        await Register(alice, "alice-perf@example.invalid");
        await Register(bob, "bob-perf@example.invalid");

        Guid contestId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var aliceId = await context.Users.Where(u => u.Email == "alice-perf@example.invalid").Select(u => u.Id).SingleAsync();
            var notice = new ExamNotice
            {
                UserId = aliceId, Title = "Concurso Painel", FileName = "edital.pdf",
                StorageName = "p1", Sha256 = new string('b', 64), Role = "Cargo", Board = "FGV"
            };
            context.Notices.Add(notice);
            await context.SaveChangesAsync();
            contestId = notice.Id;

            var topics = new TopicService(new TopicRepository(context), context, new NoticeRepository(context));
            var questions = new QuestionService(new QuestionRepository(context), new TopicRepository(context), context);
            var study = new StudyService(new StudyRepository(context), new QuestionRepository(context), topics, context);

            // Create 6 topics with distinct accuracies (0%, 0%, 50%, 50%, 100%, 100%) + 1 unanswered question
            for (var i = 0; i < 6; i++)
            {
                var t = await topics.Create(aliceId, new($"Tema {i}", null, contestId), default);
                var q = await questions.Save(aliceId, $"Questão do tema {i} para testar ranking do painel.",
                    ["A", "B", "C"], 0, [t.Id], QuestionOrigin.AiGenerated, "FGV", "Concurso Painel", "Cargo",
                    2026, null, "prompt:test", "fake", "Explicação.", default, contestId);
                var s = await study.Start(aliceId, new([t.Id], null, 1, contestId), default);
                var correct = i >= 2;
                var choice = correct ? q.CorrectAlternativeId : q.Alternatives.First(a => a.Id != q.CorrectAlternativeId).Id;
                await study.Answer(aliceId, s.Id, s.Items[0].Id, choice, default);
            }
            var extraTopic = await topics.Create(aliceId, new("Tema Inédito", null, contestId), default);
            await questions.Save(aliceId, "Questão inédita para o painel de revisão.",
                ["A", "B", "C"], 0, [extraTopic.Id], QuestionOrigin.AiGenerated, "FGV", "Concurso Painel", "Cargo",
                2026, null, "prompt:test", "fake", "Explicação.", default, contestId);
        }

        var dash = await Body(await alice.GetAsync($"/api/dashboard?contestId={contestId}"));
        Assert.Equal(7, dash.GetProperty("topics").GetInt32());
        Assert.Equal(7, dash.GetProperty("questions").GetInt32());
        Assert.Equal(6, dash.GetProperty("answered").GetInt32());
        Assert.Equal(4, dash.GetProperty("correct").GetInt32());
        Assert.Equal(1, dash.GetProperty("unansweredCount").GetInt32());
        Assert.Equal(2, dash.GetProperty("wrongNotebookCount").GetInt32());
        Assert.Equal(2, dash.GetProperty("dueForReviewCount").GetInt32());
        var weakest = dash.GetProperty("weakestTopics");
        Assert.Equal(5, weakest.GetArrayLength());
        Assert.Equal(0.0, weakest[0].GetProperty("accuracy").GetDouble());
        Assert.Equal(0.0, weakest[1].GetProperty("accuracy").GetDouble());

        // HTTP /api/reporting/performance isolation: Bob sees zero data for Alice's contestId
        var bobPerf = await Body(await bob.GetAsync($"/api/reporting/performance?contestId={contestId}&period=30d"));
        Assert.Equal(0, bobPerf.GetProperty("summary").GetProperty("answered").GetInt32());
        Assert.Equal(0, bobPerf.GetProperty("topics").GetArrayLength());

        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/reporting/performance")).StatusCode);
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

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;
        public override DateTimeOffset GetUtcNow() => current;
    }
}
