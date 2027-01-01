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
