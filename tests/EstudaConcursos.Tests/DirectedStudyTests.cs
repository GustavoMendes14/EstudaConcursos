using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class DirectedStudyTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private MutableTimeProvider clock = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    private TopicService CreateTopics() => new(new TopicRepository(db), db, new NoticeRepository(db));
    private QuestionService CreateQuestions() => new(new QuestionRepository(db), new TopicRepository(db), db);
    private StudyService CreateStudy() => new(new StudyRepository(db), new QuestionRepository(db), CreateTopics(), db, clock);

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new StudyDbContext(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection).Options);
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

    private async Task<Question> CreateQuestion(string userId, Guid? contestId, Guid topicId, string label, QuestionOrigin origin = QuestionOrigin.AiGenerated) =>
        await CreateQuestions().Save(
            userId,
            $"Questão sintética {label}: qual alternativa corresponde ao enunciado?",
            ["Opção A", "Opção B", "Opção C"],
            1,
            [topicId],
            origin,
            "VUNESP",
            "Concurso Teste",
            "Analista",
            2026,
            origin == QuestionOrigin.PreviousExam ? "https://www.vunesp.com.br/teste" : null,
            origin == QuestionOrigin.PreviousExam ? "Q1" : "prompt:test",
            origin == QuestionOrigin.AiGenerated ? "fake-model" : null,
            "Explicação preparada de teste.",
            default,
            contestId);

    private async Task RecordAnswerAt(StudyService study, string userId, Guid sessionId, Guid itemId, Guid alternativeId, DateTimeOffset answeredAt)
    {
        await study.Answer(userId, sessionId, itemId, alternativeId, default);
        await db.StudyItems.Where(x => x.Id == itemId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AnsweredAt, answeredAt));
    }

    [Fact]
    public async Task UnansweredModeSelectsOnlyUnseenQuestionsAndReturns409WhenExhausted()
    {
        var contest = await CreateContest("alice", "Concurso A");
        var topic = await CreateTopics().Create("alice", new("Português", null, contest.Id), default);
        var q1 = await CreateQuestion("alice", contest.Id, topic.Id, "Q1");
        var q2 = await CreateQuestion("alice", contest.Id, topic.Id, "Q2");
        var study = CreateStudy();

        var first = await study.Start("alice", new([topic.Id], null, 1, contest.Id, StudySelectionMode.Unanswered), default);
        var firstItem = Assert.Single(first.Items);
        await study.Answer("alice", first.Id, firstItem.Id, firstItem.QuestionId == q1.Id ? q1.CorrectAlternativeId : q2.CorrectAlternativeId, default);

        var second = await study.Start("alice", new([topic.Id], null, 5, contest.Id, StudySelectionMode.Unanswered), default);
        var secondItem = Assert.Single(second.Items);
        Assert.NotEqual(firstItem.QuestionId, secondItem.QuestionId);
        await study.Answer("alice", second.Id, secondItem.Id, secondItem.QuestionId == q1.Id ? q1.CorrectAlternativeId : q2.CorrectAlternativeId, default);

        var exhausted = await Assert.ThrowsAsync<AppException>(() =>
            study.Start("alice", new([topic.Id], null, 5, contest.Id, StudySelectionMode.Unanswered), default));
        Assert.Equal(409, exhausted.Status);
        Assert.Equal("Você já respondeu todas as questões disponíveis para esses filtros.", exhausted.Message);
    }

    [Fact]
    public async Task WrongAnswersModeTracksLatestMistakeOrderAndClearsOnRecovery()
    {
        var contest = await CreateContest("alice", "Concurso Erros");
        var topic = await CreateTopics().Create("alice", new("Direito", null, contest.Id), default);
        var q1 = await CreateQuestion("alice", contest.Id, topic.Id, "Errada Antiga");
        var q2 = await CreateQuestion("alice", contest.Id, topic.Id, "Errada Recente");
        var q3 = await CreateQuestion("alice", contest.Id, topic.Id, "Acertada");
        var study = CreateStudy();

        var empty = await Assert.ThrowsAsync<AppException>(() =>
            study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.WrongAnswers), default));
        Assert.Equal(409, empty.Status);
        Assert.Equal("Nenhum erro pendente encontrado para esses filtros.", empty.Message);

        var initial = await study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.Random), default);
        var item1 = initial.Items.Single(i => i.QuestionId == q1.Id);
        var item2 = initial.Items.Single(i => i.QuestionId == q2.Id);
        var item3 = initial.Items.Single(i => i.QuestionId == q3.Id);

        await RecordAnswerAt(study, "alice", initial.Id, item1.Id, q1.Alternatives.First(a => a.Id != q1.CorrectAlternativeId).Id, clock.GetUtcNow().AddDays(-3));
        await RecordAnswerAt(study, "alice", initial.Id, item2.Id, q2.Alternatives.First(a => a.Id != q2.CorrectAlternativeId).Id, clock.GetUtcNow().AddHours(-2));
        await RecordAnswerAt(study, "alice", initial.Id, item3.Id, q3.CorrectAlternativeId, clock.GetUtcNow().AddHours(-1));

        var wrongSession = await study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.WrongAnswers), default);
        Assert.Equal([q1.Id, q2.Id], wrongSession.Items.OrderBy(i => i.Position).Select(i => i.QuestionId).ToArray());

        // Recover q1 by answering correctly
        var recoverItem = wrongSession.Items.Single(i => i.QuestionId == q1.Id);
        await RecordAnswerAt(study, "alice", wrongSession.Id, recoverItem.Id, q1.CorrectAlternativeId, clock.GetUtcNow());

        var remaining = await study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.WrongAnswers), default);
        Assert.Equal([q2.Id], remaining.Items.Select(i => i.QuestionId).ToArray());
    }

    [Fact]
    public async Task SpacedReviewModeRespectsDueDatesPrioritizesErrorsAndIgnoresSimulationsAndReportedQuestions()
    {
        var contest = await CreateContest("alice", "Concurso SRS");
        var topic = await CreateTopics().Create("alice", new("Raciocínio", null, contest.Id), default);
        var qError = await CreateQuestion("alice", contest.Id, topic.Id, "Erro");
        var qDue = await CreateQuestion("alice", contest.Id, topic.Id, "Vencida");
        var qFuture = await CreateQuestion("alice", contest.Id, topic.Id, "Futura");
        var qReported = await CreateQuestion("alice", contest.Id, topic.Id, "Reportada");
        var study = CreateStudy();

        // Start a session at day 0 and answer all four
        var s0 = await study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.Random), default);
        var day0 = clock.GetUtcNow();
        await RecordAnswerAt(study, "alice", s0.Id, s0.Items.Single(i => i.QuestionId == qError.Id).Id,
            qError.Alternatives.First(a => a.Id != qError.CorrectAlternativeId).Id, day0);
        await RecordAnswerAt(study, "alice", s0.Id, s0.Items.Single(i => i.QuestionId == qDue.Id).Id,
            qDue.CorrectAlternativeId, day0);
        await RecordAnswerAt(study, "alice", s0.Id, s0.Items.Single(i => i.QuestionId == qFuture.Id).Id,
            qFuture.CorrectAlternativeId, day0);
        await RecordAnswerAt(study, "alice", s0.Id, s0.Items.Single(i => i.QuestionId == qReported.Id).Id,
            qReported.Alternatives.First(a => a.Id != qReported.CorrectAlternativeId).Id, day0);

        // Give qFuture a second consecutive correct answer on day 1 (next review = day 1 + 3 = day 4)
        clock.Advance(TimeSpan.FromDays(1));
        var s1 = await study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.SpacedReview), default);
        Assert.Equal(new[] { qError.Id, qReported.Id, qDue.Id, qFuture.Id }.Order().ToArray(), s1.Items.Select(i => i.QuestionId).Order().ToArray());
        // Errors must come before correct-due reviews
        var ordered = s1.Items.OrderBy(i => i.Position).Select(i => i.QuestionId).ToArray();
        Assert.Contains(ordered[0], new[] { qError.Id, qReported.Id });
        Assert.Contains(ordered[1], new[] { qError.Id, qReported.Id });
        await RecordAnswerAt(study, "alice", s1.Id, s1.Items.Single(i => i.QuestionId == qFuture.Id).Id, qFuture.CorrectAlternativeId, clock.GetUtcNow());

        // Report qReported (Available = false) -> must be excluded from summary and future sessions (Review Focus #2)
        await CreateQuestions().Report("alice", qReported.Id, new("Gabarito duvidoso no teste."), default);

        // Insert a simulation session referencing qDue with a wrong answer -> must NOT count as training attempt
        var sim = new StudySession { UserId = "alice", ContestId = contest.Id, SimulationPlan = "{}" };
        sim.Items.Add(new StudyItem
        {
            StudySessionId = sim.Id,
            QuestionId = qDue.Id,
            Position = 0,
            Snapshot = QuestionSnapshot.From(qDue).Serialize(),
            SelectedAlternativeId = qDue.Alternatives.First(a => a.Id != qDue.CorrectAlternativeId).Id,
            IsCorrect = false,
            AnsweredAt = clock.GetUtcNow().AddMinutes(5)
        });
        db.Sessions.Add(sim);
        await db.SaveChangesAsync();

        // Advance to day 2: qError (due) and qDue (1 streak from day 0 -> due day 1), qFuture (2 streak from day 1 -> due day 4, NOT due)
        clock.Advance(TimeSpan.FromDays(1));
        var summary = await study.Summary("alice", [topic.Id], null, default, contest.Id);
        Assert.Equal(3, summary.TotalAvailable);
        Assert.Equal(0, summary.Unanswered);
        Assert.Equal(1, summary.WrongAnswers);
        Assert.Equal(2, summary.DueForReview);

        var spaced = await study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.SpacedReview), default);
        Assert.Equal([qError.Id, qDue.Id], spaced.Items.OrderBy(i => i.Position).Select(i => i.QuestionId).ToArray());

        // Answer both correctly -> none due immediately after
        await RecordAnswerAt(study, "alice", spaced.Id, spaced.Items.Single(i => i.QuestionId == qError.Id).Id, qError.CorrectAlternativeId, clock.GetUtcNow());
        await RecordAnswerAt(study, "alice", spaced.Id, spaced.Items.Single(i => i.QuestionId == qDue.Id).Id, qDue.CorrectAlternativeId, clock.GetUtcNow());

        var noDue = await Assert.ThrowsAsync<AppException>(() =>
            study.Start("alice", new([topic.Id], null, 10, contest.Id, StudySelectionMode.SpacedReview), default));
        Assert.Equal(409, noDue.Status);
        Assert.Equal("Nenhuma questão vencida para revisão com esses filtros no momento.", noDue.Message);
    }

    [Fact]
    public async Task HttpSummaryAndStartSupportFiltersTopicExpansionOwnershipAndBackwardsCompat()
    {
        using var app = new ApiTestApplication();
        using var alice = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        Guid contestId, parentId, childId;
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.EnsureCreatedAsync();

        await Register(alice, "alice-directed@example.invalid");
        await Register(bob, "bob-directed@example.invalid");

        using (var scope = app.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
            var aliceId = await context.Users.Where(u => u.Email == "alice-directed@example.invalid").Select(u => u.Id).SingleAsync();
            var notice = new ExamNotice
            {
                UserId = aliceId, Title = "Concurso HTTP", FileName = "edital.pdf",
                StorageName = "k1", Sha256 = new string('a', 64), Role = "Cargo", Board = "VUNESP"
            };
            context.Notices.Add(notice);
            await context.SaveChangesAsync();
            contestId = notice.Id;

            var topics = new TopicService(new TopicRepository(context), context, new NoticeRepository(context));
            var parent = await topics.Create(aliceId, new("Direito Administrativo", null, contestId), default);
            var child = await topics.Create(aliceId, new("Licitações", parent.Id, contestId), default);
            parentId = parent.Id;
            childId = child.Id;

            var questions = new QuestionService(new QuestionRepository(context), new TopicRepository(context), context);
            await questions.Save(aliceId, "Questão de licitações gerada por IA para teste HTTP.",
                ["A", "B", "C"], 0, [childId], QuestionOrigin.AiGenerated, "VUNESP", "Concurso HTTP", "Cargo",
                2026, null, "prompt:test", "fake", "Explicação.", default, contestId);
            await questions.Save(aliceId, "Questão de concurso anterior para teste HTTP.",
                ["A", "B", "C"], 1, [childId], QuestionOrigin.PreviousExam, "VUNESP", "Concurso HTTP", "Cargo",
                2025, "https://www.vunesp.com.br/p1", "Q2", null, null, default, contestId);
        }

        // Unauthenticated -> 401
        using var anon = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync($"/api/study/summary?contestId={contestId}")).StatusCode);

        // Parent topic expands to child topic
        var summaryAll = await Body(await alice.GetAsync($"/api/study/summary?contestId={contestId}&topicIds={parentId}"));
        Assert.Equal(2, summaryAll.GetProperty("totalAvailable").GetInt32());
        Assert.Equal(2, summaryAll.GetProperty("unanswered").GetInt32());
        Assert.Equal(0, summaryAll.GetProperty("wrongAnswers").GetInt32());
        Assert.Equal(0, summaryAll.GetProperty("dueForReview").GetInt32());

        var summaryAi = await Body(await alice.GetAsync($"/api/study/summary?contestId={contestId}&topicIds={parentId}&origin=AiGenerated"));
        Assert.Equal(1, summaryAi.GetProperty("totalAvailable").GetInt32());

        // Isolation: Bob gets 404 on Alice's contest/topic
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/study/summary?contestId={contestId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/study/summary?topicIds={parentId}")).StatusCode);

        // Backwards-compatible POST /api/study/sessions without `mode`
        var legacyStart = await alice.PostAsJsonAsync("/api/study/sessions", new { topicIds = new[] { parentId }, origin = "AiGenerated", count = 5, contestId });
        var session = await Body(legacyStart);
        Assert.Equal(1, session.GetProperty("items").GetArrayLength());

        // Invalid `mode` -> 400
        using var invalidPayload = new StringContent(
            $"{{\"topicIds\":[\"{parentId}\"],\"origin\":\"AiGenerated\",\"count\":5,\"contestId\":\"{contestId}\",\"mode\":99}}",
            Encoding.UTF8, "application/json");
        var badMode = await alice.PostAsync("/api/study/sessions", invalidPayload);
        Assert.Equal(HttpStatusCode.BadRequest, badMode.StatusCode);
    }

    [Fact]
    public async Task LoadByIdsAsyncExcludesUnavailableQuestions()
    {
        var contest = await CreateContest("alice", "Concurso TOCTOU");
        var topic = await CreateTopics().Create("alice", new("Português", null, contest.Id), default);
        var available = await CreateQuestion("alice", contest.Id, topic.Id, "Disponível");
        var reported = await CreateQuestion("alice", contest.Id, topic.Id, "Reportada");
        await CreateQuestions().Report("alice", reported.Id, new("Questão com erro reportado."), default);

        var loaded = await new QuestionRepository(db).LoadByIdsAsync("alice", [available.Id, reported.Id], default);
        var only = Assert.Single(loaded);
        Assert.Equal(available.Id, only.Id);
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
        public void Advance(TimeSpan delta) => current = current.Add(delta);
    }
}
