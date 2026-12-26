using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class NoticeAnalysisTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private readonly ExamNotice notice = new() { UserId = "alice", Role = "Cargo sintético", StorageName = "fixture.pdf" };
    private readonly NoticeAi ai = new();

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(new User { Id = "alice", UserName = "alice" });
        db.Notices.Add(notice);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }

    private AiWorkflows Workflow() => new(new NoticeRepository(db), new StudyRepository(db), db, ai,
        new TopicService(new TopicRepository(db), db, new NoticeRepository(db)), new QuestionService(new QuestionRepository(db), new TopicRepository(db), db),
        new JobService(new JobRepository(db), db, ai), new NoticeFiles(), new NoticePdf());
    private BackgroundJob Job() => new() { UserId = "alice", Kind = JobKind.AnalyzeNotice, Status = JobStatus.Processing, Payload = JsonSerializer.Serialize(notice.Id) };
    private static ExtractedTopic Topic(string name = "Direitos fundamentais", string parent = "Direito Constitucional") => new(name, parent, 1, "Direitos fundamentais");

    [Fact]
    public async Task TwoRoleNoticeOnlyPublishesTopicsConfirmedForTheSelectedRole()
    {
        notice.Role = "Guarda Municipal"; notice.ResearchAfterAnalysis = false;
        ai.Roles = ["Guarda Municipal", "Fiscal de Tributos"];
        ai.Topics = [Topic(), Topic("Legislação tributária", "Exclusivo de Fiscal")];
        ai.ConfirmedTopics = [0];
        var job = Job();
        await Workflow().Process(job, default); await db.SaveChangesAsync();
        Assert.Equal(JobStatus.Partial, job.Status);
        Assert.DoesNotContain(await db.Topics.ToListAsync(), t => t.Name.Contains("Fiscal") || t.Name.Contains("tributária"));
        Assert.Single(notice.Topics);
        Assert.Equal("Guarda Municipal", ai.ReviewContext.GetProperty("selectedRole").GetString());
        Assert.Equal(2, ai.ReviewContext.GetProperty("candidates").GetArrayLength());
        Assert.Contains("Direitos fundamentais", ai.ReviewContext.GetProperty("pages")[0].GetProperty("text").GetString());
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal(1, result.RootElement.GetProperty("rejectedRoleTopics").GetInt32());
    }

    [Fact]
    public async Task MultiRoleNoticeWithoutSelectionRequiresTheUserToChooseBeforeCreatingTopics()
    {
        notice.Role = "";
        ai.Roles = ["Guarda Municipal", "Fiscal de Tributos"];
        ai.Topics = [Topic()];
        var error = await Assert.ThrowsAsync<AppException>(() => Workflow().Process(Job(), default));
        Assert.Equal(422, error.Status); Assert.Contains("vários cargos", error.Message);
        Assert.Empty(await db.Topics.ToListAsync());
        Assert.Equal(JsonValueKind.Undefined, ai.ReviewContext.ValueKind);
    }

    [Fact]
    public async Task UnknownOrAmbiguousRoleDoesNotChangeTheNoticeOrCreateTopics()
    {
        ai.Topics = [Topic()]; ai.RoleConfirmed = false;
        var error = await Assert.ThrowsAsync<AppException>(() => Workflow().Process(Job(), default));
        Assert.Equal(422, error.Status); Assert.Contains("nome completo do cargo", error.Message);
        Assert.Equal("", notice.Title); Assert.Equal("", notice.Board);
        Assert.Empty(await db.Topics.ToListAsync());
    }

    [Theory]
    [InlineData("negative")][InlineData("duplicate")][InlineData("outside")][InlineData("empty")]
    public async Task InvalidOrEmptyScopeReviewCannotPublishTopics(string kind)
    {
        ai.Topics = [Topic()];
        ai.ConfirmedTopics = kind switch { "negative" => [-1], "duplicate" => [0, 0], "outside" => [1], _ => [] };
        var error = await Assert.ThrowsAsync<AppException>(() => Workflow().Process(Job(), default));
        Assert.Equal(422, error.Status); Assert.Empty(await db.Topics.ToListAsync());
        Assert.Empty(notice.Topics);
    }

    [Theory]
    [InlineData("Meu concurso 2026", "Meu concurso 2026")]
    [InlineData("", "Edital sintético")]
    public async Task AnalysisAndReanalysisPreserveTheChosenNameOrIdentifyAnUnnamedContest(string title, string expected)
    {
        notice.Title = title;
        notice.ResearchAfterAnalysis = false;
        ai.Topics = [Topic()];
        await db.SaveChangesAsync();
        for (var i = 0; i < 2; i++)
        {
            await Workflow().Process(Job(), default);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Equal(expected, (await db.Notices.SingleAsync()).Title);
        }
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("long-name")]
    [InlineData("long-parent")]
    public async Task InvalidNamesDoNotDiscardValidTopicsOrCreateOrphanParents(string invalid)
    {
        var invalidTopic = invalid switch
        {
            "empty" => Topic(" ", "Não criar"),
            "long-name" => Topic(new string('a', 151), "Não criar"),
            _ => Topic("Não criar", new string('b', 151))
        };
        ai.Topics = [invalidTopic, Topic()];
        var job = Job();
        await Workflow().Process(job, default);
        await db.SaveChangesAsync();
        Assert.Equal(JobStatus.Partial, job.Status);
        Assert.Equal(2, await db.Topics.CountAsync());
        Assert.Single(notice.Topics);
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal(1, result.RootElement.GetProperty("rejectedNames").GetInt32());
        Assert.Contains("rejeitado", result.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task AllInvalidNamesHaveActionableFailureWithoutSavingParents()
    {
        ai.Topics = [Topic(new string('a', 151), "Não criar")];
        var error = await Assert.ThrowsAsync<AppException>(() => Workflow().Process(Job(), default));
        Assert.Equal(422, error.Status);
        Assert.Contains("150 caracteres", error.Message);
        Assert.Empty(await db.Topics.ToListAsync());
        Assert.Empty(notice.Topics);
    }

    [Fact]
    public async Task BoundaryNamesPersistAndReanalysisDoesNotDuplicateTopicsOrLinks()
    {
        ai.Topics = [Topic(new string('a', 150), new string('b', 150))];
        var workflow = Workflow();
        var first = Job();
        await workflow.Process(first, default);
        await db.SaveChangesAsync();
        await workflow.Process(Job(), default);
        await db.SaveChangesAsync();
        Assert.Equal(JobStatus.Completed, first.Status);
        Assert.Equal(2, await db.Topics.CountAsync());
        Assert.Single(notice.Topics);
        var properties = ai.Schema.GetProperty("properties").GetProperty("topics").GetProperty("items").GetProperty("properties");
        foreach (var field in new[] { "name", "parentName" })
        {
            var pattern = properties.GetProperty(field).GetProperty("pattern").GetString()!;
            Assert.Matches(pattern, new string('x', 150));
            Assert.DoesNotMatch(pattern, new string('x', 151));
        }
    }

    private sealed class NoticeAi : IAiClient
    {
        public bool Configured => true;
        public string Model => "fixture-model";
        public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public ExtractedTopic[] Topics { get; set; } = [];
        public string[] Roles { get; set; } = ["Cargo sintético"];
        public bool RoleConfirmed { get; set; } = true;
        public int[]? ConfirmedTopics { get; set; }
        public JsonElement ReviewContext { get; private set; }
        public JsonElement Schema { get; private set; }
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false, IReadOnlyCollection<string>? searchDomains = null)
        {
            if (typeof(T) == typeof(NoticeScopeReview))
            {
                ReviewContext = JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web);
                return Task.FromResult((T)(object)new NoticeScopeReview(RoleConfirmed,
                    ConfirmedTopics ?? Enumerable.Range(0, Math.Min(Topics.Length, 300)).ToArray()));
            }
            Schema = JsonSerializer.SerializeToElement(schema);
            return Task.FromResult((T)(object)new NoticeAnalysis("Edital sintético", "Fixture", Roles, Topics));
        }
    }

    private sealed class NoticePdf : IPdfTextExtractor
    {
        public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream content, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PdfPageText>>([new(1, string.Concat(Enumerable.Repeat("Direitos fundamentais. Conteúdo programático sintético para testes. ", 5)))]);
    }

    private sealed class NoticeFiles : INoticeFileStorage
    {
        public Task<Stream> OpenReadAsync(string storageName, CancellationToken ct) => Task.FromResult<Stream>(new MemoryStream());
        public Task SaveAsync(string storageName, ReadOnlyMemory<byte> contents, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string storageName, CancellationToken ct) => throw new NotSupportedException();
    }
}
