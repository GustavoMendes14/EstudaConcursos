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

public sealed class CalendarTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private readonly CalendarAi ai = new();
    private readonly ExamNotice notice = new() { UserId = "alice", Title = "Prefeitura de teste", Role = "Guarda Municipal", Sha256 = "fixture", ResearchAfterAnalysis = false };
    private const string Evidence = "Inscrições de 10/12/2026 a 20/12/2026.";
    private static readonly PdfPageText[] Pages = [new(1, "Cargo Guarda Municipal. Conteúdo programático: Matemática básica. " + Evidence + " Prova em 17 de janeiro de 2027. Recursos: data a definir. Texto de demonstração sem dados reais.")];
    private DbContextOptions<StudyDbContext> Options() => new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, ContestTests.SqliteDateModel>().Options;
    private CalendarService Service(StudyDbContext context) => new(new NoticeRepository(context), context,
        new JobRepository(context), new JobService(new JobRepository(context), context, ai), ai, new Files(), new Pdf());
    private static ExtractedCalendarEvent Candidate(string start = "2026-12-10", string end = "2026-12-20", string evidence = Evidence) => new("Inscrições", "Registration", start, end, "", 1, evidence);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync(); db = new(Options()); await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice" }, new User { Id = "bob", UserName = "bob" });
        db.Notices.Add(notice); await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }

    [Theory]
    [InlineData("2026-12-10", Evidence)]
    [InlineData("2027-01-17", "Prova em 17 de janeiro de 2027.")]
    public async Task ExtractedDatesRequireLiteralPageAndFullDates(string start, string evidence)
    {
        await Service(db).SaveExtracted(notice, Pages, [Candidate(start, "", evidence)], default);
        db.ChangeTracker.Clear(); var saved = await db.Notices.SingleAsync();
        var item = Assert.Single(CalendarService.Read(saved).Events!);
        Assert.Equal(DateOnly.Parse(start), item.StartsOn); Assert.Equal("Ai", item.Source);
        Assert.Equal(1, item.Page); Assert.Equal(evidence, item.Evidence);
        Assert.NotNull(CalendarService.Read(saved).ExtractedAt);
    }
    [Theory]
    [InlineData("2027-12-10", "2027-12-20")]
    [InlineData("2026-02-30", "")]
    [InlineData("2026-12-20", "2026-12-10")]
    [InlineData("", "2026-12-20")]
    public async Task UnsupportedOrInvalidDatesAreVisibleAsUnconfirmed(string start, string end)
    {
        await Service(db).SaveExtracted(notice, Pages, [Candidate(start, end)], default);
        var state = CalendarService.Read(notice); var item = Assert.Single(state.Events!);
        Assert.Null(item.StartsOn); Assert.Null(item.EndsOn); Assert.Equal(1, state.Rejected);
    }
    [Fact]
    public async Task InventedEvidenceIsRejectedAndUndefinedDatesRemainUndefined()
    {
        await Service(db).SaveExtracted(notice, Pages, [Candidate(evidence: "Uma frase que não existe no documento."),
            new("Recursos", "Appeal", "", "", "Data ainda não publicada.", 1, "Recursos: data a definir.")], default);
        var state = CalendarService.Read(notice); var item = Assert.Single(state.Events!);
        Assert.Equal("Recursos", item.Title); Assert.Null(item.StartsOn); Assert.Equal(1, state.Rejected);
    }
    [Fact]
    public async Task ConflictingDatesForTheSameStageAreNotChosenSilently()
    {
        await Service(db).SaveExtracted(notice, Pages, [Candidate("2026-12-10", ""), Candidate("2026-12-20", "")], default);
        var state = CalendarService.Read(notice); var item = Assert.Single(state.Events!);
        Assert.Null(item.StartsOn); Assert.Contains("divergentes", item.Notes); Assert.Equal(1, state.Rejected);
    }
    [Fact]
    public async Task ReanalysisIsIdempotentAndPreservesManualCorrectionsAndSources()
    {
        var service = Service(db);
        await service.SaveExtracted(notice, Pages, [Candidate(), Candidate()], default);
        var state = CalendarService.Read(notice); var item = Assert.Single(state.Events!);
        await service.Update("alice", notice.Id, new(state.Revision, [new(item.Id, item.Title, item.Kind, new(2026, 12, 11), item.EndsOn, "Conferido no comunicado.")]), default);
        await service.SaveExtracted(notice, Pages, [Candidate()], default);
        item = Assert.Single(CalendarService.Read(notice).Events!);
        Assert.Equal(new DateOnly(2026, 12, 11), item.StartsOn); Assert.Equal("Manual", item.Source); Assert.Equal(Evidence, item.Evidence);
    }
    [Fact]
    public async Task OwnershipVersionAndIntervalsAreValidated()
    {
        var service = Service(db);
        Assert.Empty(await service.List("bob", default));
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => service.Update("bob", notice.Id, new(0, []), default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => service.RequestExtraction("bob", notice.Id, default))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => service.Update("alice", notice.Id, new(8, []), default))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => service.Update("alice", notice.Id,
            new(0, [new(Guid.Empty, "Prova", "Exam", new(2027, 1, 17), new(2026, 1, 1))]), default))).Status);
        var saved = await service.Update("alice", notice.Id, new(0, [new(Guid.Empty, "Prova a definir", "Exam", null, null)]), default);
        Assert.Null(Assert.Single(saved.Events).StartsOn);
    }
    [Fact]
    public async Task ConcurrentExtractionCannotOverwriteAUserEdit()
    {
        await using var staleDb = new StudyDbContext(Options());
        var stale = await staleDb.Notices.SingleAsync();
        await Service(db).Update("alice", notice.Id, new(0, [new(Guid.Empty, "Prova", "Exam", new(2027, 1, 17), null)]), default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Service(staleDb).SaveExtracted(stale, Pages, [Candidate()], default));
        db.ChangeTracker.Clear(); Assert.Equal("Manual", Assert.Single(CalendarService.Read(await db.Notices.SingleAsync()).Events!).Source);
    }
    [Fact]
    public async Task DedicatedExtractionRunsAsAJobAndDoesNotReanalyzeTopics()
    {
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.ExtractNoticeDates, Payload = JsonSerializer.Serialize(notice.Id) };
        await Service(db).Extract(job, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Single(CalendarService.Read(notice).Events!);
        Assert.Equal([typeof(ExtractedCalendar)], ai.Calls); Assert.Empty(await db.Topics.ToArrayAsync());
    }
    [Fact]
    public async Task UploadAnalysisAlsoExtractsTheCalendarWithoutAnExtraAiCall()
    {
        var repo = new NoticeRepository(db); var topics = new TopicService(new TopicRepository(db), db, repo);
        var workflow = new AiWorkflows(repo, new StudyRepository(db), db, ai, topics,
            new QuestionService(new QuestionRepository(db), new TopicRepository(db), db),
            new JobService(new JobRepository(db), db, ai), new Files(), new Pdf(), calendar: Service(db));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.AnalyzeNotice, Payload = JsonSerializer.Serialize(notice.Id) };
        await workflow.Process(job, default);
        Assert.Single(CalendarService.Read(notice).Events!);
        Assert.Equal([typeof(NoticeAnalysis), typeof(NoticeScopeReview)], ai.Calls);
        Assert.Single(notice.Topics);
    }
    [Fact]
    public async Task RepeatedRequestsReuseThePendingExtractionJob()
    {
        var service = Service(db);
        var first = await service.RequestExtraction("alice", notice.Id, default);
        var second = await service.RequestExtraction("alice", notice.Id, default);
        Assert.Equal(first.Id, second.Id); Assert.Single(await db.Jobs.ToListAsync());
    }
    private sealed class CalendarAi : IAiClient
    {
        public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public bool Configured => true; public string Model => "fixture"; public List<Type> Calls { get; } = [];
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false, IReadOnlyCollection<string>? searchDomains = null)
        {
            Calls.Add(typeof(T));
            object result = typeof(T) == typeof(ExtractedCalendar) ? new ExtractedCalendar([Candidate()]) :
                typeof(T) == typeof(NoticeAnalysis) ? new NoticeAnalysis("Teste", "VUNESP", ["Guarda Municipal"], [new("Matemática básica", "", 1, "Matemática básica")], [Candidate()]) : new NoticeScopeReview(true, [0]);
            return Task.FromResult((T)result);
        }
    }
    private sealed class Files : INoticeFileStorage
    {
        public Task SaveAsync(string name, ReadOnlyMemory<byte> content, CancellationToken ct) => Task.CompletedTask;
        public Task<Stream> OpenReadAsync(string name, CancellationToken ct) => Task.FromResult<Stream>(new MemoryStream());
        public Task DeleteAsync(string name, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class Pdf : IPdfTextExtractor
    {
        public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream content, CancellationToken ct) => Task.FromResult<IReadOnlyList<PdfPageText>>(Pages);
    }
}
