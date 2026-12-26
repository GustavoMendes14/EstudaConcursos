using System.Net;
using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Xunit;
namespace EstudaConcursos.Tests;

public sealed class ContestTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private readonly ExamNotice first = new() { UserId = "alice", Title = "Concurso um", Role = "Cargo um", Board = "Banca Fixture", SourceDomains = "example.org", Sha256 = "one" };
    private readonly ExamNotice second = new() { UserId = "alice", Title = "Concurso dois", Board = "Banca Fixture", Sha256 = "two" };
    private readonly ExamNotice other = new() { UserId = "bob", Title = "Concurso de terceiro", Sha256 = "other" };
    private readonly FakeAi ai = new();
    private readonly SourceReader reader = new();
    private TopicService Topics => new(new TopicRepository(db), db, new NoticeRepository(db));
    private QuestionService Questions => new(new QuestionRepository(db), new TopicRepository(db), db);
    private JobService Jobs => new(new JobRepository(db), db, ai);
    private PreviousExamSearch Search => new(ai, reader, new ExamSourceRepository(db), Questions, db);
    private AiWorkflows Workflows => new(new NoticeRepository(db), new StudyRepository(db), db, ai, Topics, Questions, Jobs, new Files(), new Pdf(), Search);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync(); db = new(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection)
            .ReplaceService<IModelCustomizer, SqliteDateModel>().Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice" }, new User { Id = "bob", UserName = "bob" });
        db.Notices.AddRange(first, second, other); await db.SaveChangesAsync();
    }
    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }
    private Task<Topic> Topic(ExamNotice contest, string name = "Matemática", Guid? parentId = null) => Topics.Create("alice", new(name, parentId, contest.Id), default);
    private Task<Question> Question(Topic topic, Guid? contestId = null) => Questions.Save("alice", "Questão sintética: quanto é dois mais dois?", ["Três", "Quatro"], 1,
        [topic.Id], QuestionOrigin.AiGenerated, "Banca Fixture", "Origem sintética", "", null, null, "fixture", "fixture-model", "Fixture", default, contestId);

    [Fact]
    public async Task SameTopicNamesAreIndependentAndParentsCannotCrossContestsOrOwners()
    {
        var one = await Topic(first); var two = await Topic(second);
        Assert.NotEqual(one.Id, two.Id);
        Assert.Equal(one.Id, (await Topic(first)).Id);
        Assert.Single(await Topics.List("alice", default, first.Id));
        Assert.Empty(await Topics.List("alice", default));
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Topic(second, "Filho", one.Id))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Topic(other))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Topics.Update("alice", one.Id, new("Mover", null, second.Id), default))).Status);
    }
    [Fact]
    public async Task FingerprintsAndRandomSessionsAreScopedToOneContest()
    {
        var one = await Topic(first); var two = await Topic(second);
        var q1 = await Question(one); var q2 = await Question(two);
        Assert.NotEqual(q1.Id, q2.Id); Assert.Equal(q1.Fingerprint, q2.Fingerprint);
        Assert.Equal(q1.Id, (await Question(one)).Id);
        var conflict = await Assert.ThrowsAsync<AppException>(() => Questions.Save("alice", q1.Statement, ["Três", "Quatro"], 0,
            [one.Id], QuestionOrigin.AiGenerated, "Banca Fixture", "Origem sintética", "", null, null, "fixture", "fixture-model", "Fixture", default, first.Id));
        Assert.Equal(409, conflict.Status);
        Assert.Equal("Quatro", q1.Alternatives.Single(a => a.Id == q1.CorrectAlternativeId).Text);
        Assert.Single((await Questions.List("alice", 1, default, first.Id)).Items);
        await Assert.ThrowsAsync<AppException>(() => Question(one, second.Id));
        var studies = new StudyService(new StudyRepository(db), new QuestionRepository(db), Topics, db);
        var session = await studies.Start("alice", new([], null, 10, first.Id), default);
        Assert.Equal(first.Id, session.ContestId); Assert.Equal(q1.Id, Assert.Single(session.Items).QuestionId);
        Assert.Null(StudyService.View(session).Items[0].CorrectAlternativeId);
        await studies.Answer("alice", session.Id, session.Items[0].Id, q1.CorrectAlternativeId, default);
        var reports = new ReportingQueries(db);
        var totals = await reports.GetTotalsAsync("alice", default, first.Id);
        Assert.Equal(1, totals.Topics); Assert.Equal(1, totals.Questions); Assert.Equal(1, totals.Answered);
        Assert.Equal(0, (await reports.GetTotalsAsync("alice", default, second.Id)).Answered);
        Assert.Single((await reports.GetHistoryAsync("alice", 1, default, first.Id)).Items);
        Assert.Empty((await reports.GetHistoryAsync("alice", 1, default, second.Id)).Items);
        await Assert.ThrowsAsync<AppException>(() => studies.Start("alice", new([two.Id], null, 10, first.Id), default));
        await Assert.ThrowsAsync<AppException>(() => studies.Start("alice", new([], null, 10, other.Id), default));
    }
    [Fact]
    public async Task BulkGenerationCreatesOneDurableTaskPerTopicAndRetriesOnlyFailures()
    {
        var one = await Topic(first); var two = await Topic(first, "Direito"); await Topic(second);
        var parent = await Workflows.RequestGeneration("alice", new(Guid.Empty, "ignorada", 2, first.Id, true), default);
        var children = await new JobRepository(db).ChildrenAsync("alice", parent.Id, default);
        Assert.Equal(2, children.Count);
        Assert.All(children, child => { Assert.Equal(first.Id, child.ContestId); Assert.Equal(JobKind.GenerateQuestions, child.Kind); });
        Assert.Equal(1, await new JobRepository(db).CountActiveAsync("alice", default));
        Assert.Equal(parent.Id, (await Workflows.RequestGeneration("alice", new(Guid.Empty, "", 2, first.Id, true), default)).Id);
        var tracked = await db.Jobs.SingleAsync(x => x.Id == children[0].Id); tracked.Status = JobStatus.Completed; tracked.Attempts = 1;
        var failed = await db.Jobs.SingleAsync(x => x.Id == children[1].Id); failed.Status = JobStatus.Failed; failed.Attempts = 1; failed.Error = "Fixture";
        parent.Status = JobStatus.Partial; await db.SaveChangesAsync();
        await Jobs.Retry("alice", parent.Id, default);
        Assert.Equal(JobStatus.Completed, tracked.Status); Assert.Equal(JobStatus.Queued, failed.Status); Assert.Null(failed.Error);
        await Assert.ThrowsAsync<AppException>(() => Workflows.RequestGeneration("bob", new(Guid.Empty, "", 1, first.Id, true), default));
        Assert.Equal(2, (await Jobs.Get("alice", parent.Id, default)).Children!.Count);
        failed.Status = JobStatus.Failed; tracked.Status = JobStatus.Completed;
        await db.SaveChangesAsync(); await JobWorker.RefreshBatches(db, default);
        Assert.Equal(JobStatus.Partial, parent.Status);
        using var progress = JsonDocument.Parse(parent.Result!);
        Assert.Equal(2, progress.RootElement.GetProperty("processed").GetInt32());
        await Assert.ThrowsAsync<AppException>(() => Jobs.Get("bob", parent.Id, default));
    }
    [Fact]
    public async Task AnalysisQueuesResearchForEveryCreatedTopicWithoutDuplicatingItOnReanalysis()
    {
        ai.Analysis = true;
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.AnalyzeNotice, Status = JobStatus.Processing, Payload = JsonSerializer.Serialize(first.Id) };
        await Workflows.Process(job, default);
        await Workflows.Process(job, default);
        Assert.Equal(JobStatus.Completed, job.Status);
        var parent = await db.Jobs.SingleAsync(x => x.Kind == JobKind.ResearchContest);
        var children = await new JobRepository(db).ChildrenAsync("alice", parent.Id, default);
        Assert.Equal(2, children.Count);
        Assert.All(children, child => Assert.Equal(first.Id, child.ContestId));
        Assert.Equal(2, await db.Topics.CountAsync(x => x.ContestId == first.Id));
    }
    [Fact]
    public async Task ResearchBoardFilterIsSavedForOneTopicWithoutChangingTheContest()
    {
        var topic = await Topic(first);
        var job = await Workflows.RequestSearch("alice", new(topic.Id, "ignorada", first.Id, BoardFilter: "  Fundação Vunesp  "), default);
        var saved = JsonSerializer.Deserialize<SearchInput>(job.Payload)!;
        Assert.Equal("VUNESP", saved.Board); Assert.Equal(first.Id, saved.ContestId);
        Assert.Equal("Banca Fixture", first.Board); Assert.Equal("example.org", first.SourceDomains);
        Assert.Equal(["vunesp.com.br", "gov.br", "jus.br", "edu.br"], Search.RequireSources(first, saved.Board));
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice",
            new(topic.Id, "", first.Id, BoardFilter: new string('x', 151)), default))).Status);
    }
    [Fact]
    public async Task InstitutionalDocumentsFromTheSelectedBoardAreImportedWithoutChangingTheContestOrItsCustomSources()
    {
        var topic = await Topic(first); var originals = PrepareVunespQuestions(10);
        var candidates = originals.Select(q => q with {
            QuestionUrl = q.QuestionUrl.Replace("vunesp.com.br", "prefeitura.sp.gov.br"),
            AnswerUrl = q.AnswerUrl.Replace("vunesp.com.br", "prefeitura.sp.gov.br") }).ToArray();
        for (var i = 0; i < candidates.Length; i++) {
            reader.Documents[candidates[i].QuestionUrl] = reader.Documents[originals[i].QuestionUrl];
            reader.Documents[candidates[i].AnswerUrl] = reader.Documents[originals[i].AnswerUrl];
        }
        ai.Batches.Enqueue(new([], candidates));
        var job = await Workflows.RequestSearch("alice", new(topic.Id, "", first.Id, BoardFilter: "VUNESP"), default);
        await Workflows.Process(job, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync());
        Assert.All(await db.Questions.ToListAsync(), q => {
            Assert.Equal("Fundação Vunesp", q.Board); Assert.Equal(QuestionOrigin.PreviousExam, q.Origin);
            Assert.StartsWith("https://prefeitura.sp.gov.br/", q.SourceUrl);
        });
        Assert.Equal("example.org", first.SourceDomains);
        Assert.Equal(["example.org"], Search.RequireSources(first));
        Assert.Contains("gov.br", ai.Contexts[0].GetProperty("allowedDomains").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("correctIndex", JobResponse.From(job).Result!.ToJsonString());
    }
    [Fact]
    public async Task BulkResearchPreservesTheSelectedBoardAndDoesNotReuseAnActiveSearchWithAnotherFilter()
    {
        await Topic(first); await Topic(first, "Direito");
        var parent = await Workflows.RequestSearch("alice", new(Guid.Empty, "", first.Id, 10, true, "VUNESP"), default);
        var children = await new JobRepository(db).ChildrenAsync("alice", parent.Id, default);
        Assert.Equal(2, children.Count);
        Assert.All(children, child => Assert.Equal("VUNESP", JsonSerializer.Deserialize<SearchInput>(child.Payload)!.Board));
        Assert.Equal(parent.Id, (await Workflows.RequestSearch("alice", new(Guid.Empty, "", first.Id, 10, true, "Fundação Vunesp"), default)).Id);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice", new(Guid.Empty, "", first.Id, 10, true, "FGV"), default))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice", new(Guid.Empty, "", first.Id, 20, true, "VUNESP"), default))).Status);
        Assert.Equal(3, await db.Jobs.CountAsync());
    }
    [Fact]
    public async Task ResearchUsesTheQueuedBoardAndRejectsQuestionsFromOtherBoards()
    {
        var topic = await Topic(first); var vunesp = PrepareVunespQuestions(10);
        ai.Batches.Enqueue(new([], [vunesp[0] with { Board = "FGV" }, ..vunesp.Skip(1)]));
        ai.Batches.Enqueue(new([], [vunesp[0]]));
        var job = await Workflows.RequestSearch("alice", new(topic.Id, "", first.Id, BoardFilter: "VUNESP"), default);
        first.Board = "FCC"; first.SourceDomains = "concursosfcc.com.br"; await db.SaveChangesAsync();
        await Workflows.Process(job, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync());
        Assert.All(ai.Contexts, context => Assert.Equal("VUNESP", context.GetProperty("board").GetString()));
        Assert.All(await db.Questions.ToListAsync(), q => Assert.Equal("Fundação Vunesp", q.Board));
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal("VUNESP", result.RootElement.GetProperty("board").GetString());
        Assert.Equal(1, result.RootElement.GetProperty("rejected").GetInt32());
        Assert.Contains("banca VUNESP", result.RootElement.GetProperty("message").GetString());
    }
    [Fact]
    public async Task ResearchDoesNotCountOrRelabelAnExistingQuestionFromAnotherBoard()
    {
        var sourceTopic = await Topic(first); var targetTopic = await Topic(first, "Outro tema");
        var candidates = PrepareVunespQuestions(10); var sample = candidates[0];
        var existing = await Questions.Save("alice", sample.Statement, sample.Alternatives, sample.CorrectIndex,
            [sourceTopic.Id], QuestionOrigin.PreviousExam, "FGV", "Prova fixture FGV", "", 2025,
            "https://example.org/fgv.pdf", "fixture-1", null, null, default, first.Id);
        ai.Batches.Enqueue(new([], candidates)); ai.Batches.Enqueue(new([], [])); ai.Batches.Enqueue(new([], []));
        var job = await Workflows.RequestSearch("alice", new(targetTopic.Id, "", first.Id, BoardFilter: "VUNESP"), default);
        await Workflows.Process(job, default);
        Assert.Equal(JobStatus.Partial, job.Status); Assert.Equal("FGV", existing.Board);
        Assert.DoesNotContain(existing.Topics, link => link.TopicId == targetTopic.Id);
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal(9, result.RootElement.GetProperty("imported").GetInt32());
        Assert.Equal(1, result.RootElement.GetProperty("missing").GetInt32());
        Assert.Equal(9, await db.Questions.CountAsync(q => q.Topics.Any(link => link.TopicId == targetTopic.Id)));
    }
    private FoundExamQuestion[] PrepareVunespQuestions(int count)
    {
        var originals = PrepareQuestions(count);
        var questions = originals.Select(q => q with { Board = "Fundação Vunesp",
            QuestionUrl = q.QuestionUrl.Replace("example.org", "vunesp.com.br"),
            AnswerUrl = q.AnswerUrl.Replace("example.org", "vunesp.com.br") }).ToArray();
        for (var i = 0; i < originals.Length; i++)
        {
            reader.Documents[questions[i].QuestionUrl] = "Fundação Vunesp " + reader.Documents[originals[i].QuestionUrl];
            reader.Documents[questions[i].AnswerUrl] = reader.Documents[originals[i].AnswerUrl];
        }
        ai.ExpectedDomain = "vunesp.com.br";
        return questions;
    }
    [Theory]
    [InlineData("Fundação Vunesp", "VUNESP", true)]
    [InlineData("Fundação Carlos Chagas", "FCC", true)]
    [InlineData("Fundação Getulio Vargas", "FGV", true)]
    [InlineData("vunesp", "VUNESP", true)]
    [InlineData("Outra VUNESP", "VUNESP", false)]
    [InlineData("FGV", "VUNESP", false)]
    public void BoardFilterMatchesAliasesButNotOtherBoards(string actual, string selected, bool matches) =>
        Assert.Equal(matches, ExamBoardRules.Matches(actual, selected));
    [Fact]
    public async Task BulkResearchUsesRequestedTargetForEveryOwnedContestTopic()
    {
        await Topic(first); await Topic(first, "Direito"); await Topic(second);
        var parent = await Workflows.RequestSearch("alice", new(Guid.Empty, "ignorada", first.Id, 15, true), default);
        Assert.Equal(JobKind.ResearchContest, parent.Kind);
        var children = await new JobRepository(db).ChildrenAsync("alice", parent.Id, default);
        Assert.Equal(2, children.Count);
        Assert.All(children, child => {
            var input = JsonSerializer.Deserialize<SearchInput>(child.Payload)!;
            Assert.Equal(first.Id, input.ContestId); Assert.Equal(first.Board, input.Board);
            Assert.Equal(15, input.Count); Assert.False(input.AllTopics);
        });
        Assert.Equal(parent.Id, (await Workflows.RequestSearch("alice", new(Guid.Empty, "", first.Id, 15, true), default)).Id);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("bob", new(Guid.Empty, "", first.Id, 10, true), default))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice", new(Guid.Empty, "", null, 10, true), default))).Status);
    }
    [Theory]
    [InlineData(0)][InlineData(3)][InlineData(9)][InlineData(51)]
    public async Task ResearchRejectsTargetsOutsideTenToFifty(int count)
    {
        var topic = await Topic(first);
        var failure = await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice", new(topic.Id, "", first.Id, count), default));
        Assert.Equal(400, failure.Status); Assert.Empty(await db.Jobs.ToListAsync());
    }
    [Fact]
    public async Task SingleTopicResearchDefaultsToTenAndRejectsCrossContestTopicsAndMissingSources()
    {
        var topic = await Topic(first); var noSources = await Topic(second);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice", new(topic.Id, "", second.Id), default))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice", new(noSources.Id, "", second.Id), default))).Status);
        var legacyInput = JsonSerializer.Deserialize<SearchInput>(JsonSerializer.Serialize(new { TopicId = topic.Id, Board = "ignorada", ContestId = first.Id }))!;
        var job = await Workflows.RequestSearch("alice", legacyInput, default);
        var saved = JsonSerializer.Deserialize<SearchInput>(job.Payload)!;
        Assert.Equal(10, saved.Count); Assert.Equal(first.Board, saved.Board);
    }
    [Fact]
    public async Task SourcesOnlySearchReadsDocumentsExtractsAndPersistsTenRealQuestionsWithPrivateAnswers()
    {
        var topic = await Topic(first); var candidates = PrepareDocumentQuestions(10);
        ai.Batches.Enqueue(new([new("Prova e gabarito", candidates[0].QuestionUrl, candidates[0].AnswerUrl)], []));
        ai.Extractions.Enqueue(new(candidates.Select(q => new GroundedExamQuestion(q, true, q.Statement)).ToArray()));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id, Status = JobStatus.Processing };
        db.Jobs.Add(job); await db.SaveChangesAsync(); await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Null(job.Error); Assert.Equal(1, ai.SearchCalls); Assert.Equal(1, ai.ExtractionCalls);
        var saved = await db.Questions.Include(q => q.Alternatives).Include(q => q.Topics).ToListAsync();
        Assert.Equal(10, saved.Count); Assert.All(saved, q => { Assert.Equal(QuestionOrigin.PreviousExam, q.Origin);
            Assert.Equal(candidates[0].QuestionUrl, q.SourceUrl); Assert.Equal(candidates[0].AnswerUrl, q.AnswerSourceUrl);
            Assert.Contains(q.Topics, t => t.TopicId == topic.Id); Assert.Equal(2, q.Alternatives.Count); Assert.Equal("Quatro", q.Alternatives.Single(a => a.Id == q.CorrectAlternativeId).Text); });
        Assert.Contains("examText", ai.ExtractionContexts[0].GetRawText()); Assert.Equal(10, JsonDocument.Parse(job.Result!).RootElement.GetProperty("imported").GetInt32());
        Assert.DoesNotContain("correctIndex", JobResponse.From(job).Result!.ToJsonString());
        var studies = new StudyService(new StudyRepository(db), new QuestionRepository(db), Topics, db);
        var session = await studies.Start("alice", new([topic.Id], QuestionOrigin.PreviousExam, 10, first.Id), default);
        Assert.Equal(10, session.Items.Count); Assert.All(session.Items, i => Assert.Null(StudyService.ItemView(i).CorrectAlternativeId));
    }
    [Fact]
    public async Task ExistingLinksFromOldCheckpointAreImportedBeforeAnotherWebSearch()
    {
        var topic = await Topic(first); var candidates = PrepareDocumentQuestions(10);
        var found = new FoundExamSource("Prova anterior", candidates[0].QuestionUrl, candidates[0].AnswerUrl);
        db.ExamSources.Add(new ExamSource { UserId = "alice", TopicId = topic.Id, ContestId = first.Id,
            Title = found.Title, Url = found.Url, AnswerUrl = found.AnswerUrl }); await db.SaveChangesAsync();
        ai.Extractions.Enqueue(new(candidates.Select(q => new GroundedExamQuestion(q, true, q.Statement)).ToArray()));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id,
            Checkpoint = JsonSerializer.Serialize(new { Rounds = 3, Batch = (PreviousExamResult?)null, Processed = 0,
                QuestionIds = Array.Empty<Guid>(), Rejected = 0, Duplicates = 0, Excluded = Array.Empty<SearchExclusion>(), Sources = new[] { found } }) };
        await Search.Process(job, topic, first, default);
        Assert.Equal(0, ai.SearchCalls); Assert.Equal(1, ai.ExtractionCalls); Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(10, await db.Questions.CountAsync());
    }
    [Fact]
    public async Task ExtractionCursorResumesWithoutCallingAiAgainOrDuplicatingSavedQuestions()
    {
        var topic = await Topic(first); var candidates = PrepareDocumentQuestions(10);
        ai.Batches.Enqueue(new([new("Prova anterior", candidates[0].QuestionUrl, candidates[0].AnswerUrl)], []));
        ai.Extractions.Enqueue(new(candidates.Select(q => new GroundedExamQuestion(q, true, q.Statement)).ToArray()));
        var failing = new ImportUnitOfWork(db);
        var service = new PreviousExamSearch(ai, reader, new ExamSourceRepository(db), Questions, failing);
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id, Status = JobStatus.Processing };
        db.Jobs.Add(job); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.Process(job, topic, first, default));
        Assert.Equal(6, await db.Questions.CountAsync()); db.ChangeTracker.Clear(); job = await db.Jobs.SingleAsync(j => j.Id == job.Id);
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync()); Assert.Equal(1, ai.ExtractionCalls);
        Assert.Equal(1, ai.SearchCalls);
    }
    [Fact]
    public async Task LandingPageSelectsOnlyObservedDocumentLinksAndDoesNotFollowInventedUrls()
    {
        var topic = await Topic(first); var candidates = PrepareDocumentQuestions(10);
        const string page = "https://example.org/contest";
        reader.RichDocuments[page] = new(page, "Publicações: prova objetiva e gabarito definitivo.",
            [new("Prova", candidates[0].QuestionUrl), new("Gabarito definitivo", candidates[0].AnswerUrl)]);
        ai.Batches.Enqueue(new([new("Concurso", page, "")], []));
        ai.Selections.Enqueue(new(candidates[0].QuestionUrl, candidates[0].AnswerUrl));
        ai.Extractions.Enqueue(new(candidates.Select(q => new GroundedExamQuestion(q, true, q.Statement)).ToArray()));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id };
        await Search.Process(job, topic, first, default); Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync());
        ai.Selections.Enqueue(new("https://example.org/invented.pdf", candidates[0].AnswerUrl));
        var result = await new ExamDocumentQuestionExtractor(ai).Extract(new("Concurso", page, ""), topic.Name, first.Board, 10,
            ["example.org"], url => reader.ReadDocument(url, ["example.org"], default), [], default);
        Assert.Empty(result.Questions); Assert.Equal("missing_document_pair", result.Issue);
        Assert.DoesNotContain("https://example.org/invented.pdf", reader.Requests);
    }
    [Fact]
    public async Task UnrelatedInventedOrIncorrectlyAnsweredExtractionsDoNotEnterTheBankAndLinksAloneFail()
    {
        var topic = await Topic(first); var candidates = PrepareDocumentQuestions(4);
        ai.Batches.Enqueue(new([new("Prova", candidates[0].QuestionUrl, candidates[0].AnswerUrl)], []));
        ai.Extractions.Enqueue(new([new(candidates[0], false, candidates[0].Statement), new(candidates[1], true, "Trecho que não existe no documento"),
            new(candidates[2] with { CorrectIndex = 0 }, true, candidates[2].Statement),
            new(candidates[3] with { Statement = "Enunciado inventado que nunca aparece na prova original." }, true, "Enunciado inventado")]));
        for (var i = 0; i < 2; i++) ai.Batches.Enqueue(new([], []));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id, Attempts = 1 };
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Failed, job.Status); Assert.Empty(await db.Questions.ToListAsync());
        Assert.Contains("Nenhuma questão", job.Error); Assert.Equal("no_questions", JsonDocument.Parse(job.Result!).RootElement.GetProperty("phase").GetString());
        // Explicit retry gets a new search budget while preserving the checkpoint's confirmed question IDs.
        ai.Extractions.Enqueue(new(candidates.Select(q => new GroundedExamQuestion(q, true, q.Statement)).ToArray()));
        for (var i = 0; i < 3; i++) ai.Batches.Enqueue(new([], []));
        job.Attempts = 2; await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Partial, job.Status); Assert.Equal(4, await db.Questions.CountAsync());
    }
    [Fact]
    public async Task BlockedSourcesAreReportedAndReadOnlyOncePerAttemptAndCanRecoverOnRetry()
    {
        var topic = await Topic(first); reader.BlockedStatus = 403;
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id, Attempts = 1 };
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Failed, job.Status); Assert.Empty(await db.Questions.ToListAsync());
        Assert.Contains("HTTP 403", job.Error);
        using var result = JsonDocument.Parse(job.Result!);
        var failure = Assert.Single(result.RootElement.GetProperty("sourceFailures").EnumerateArray());
        Assert.Equal("example.org", failure.GetProperty("host").GetString());
        Assert.Equal(403, failure.GetProperty("httpStatus").GetInt32());
        Assert.Contains("importação manual", result.RootElement.GetProperty("nextStep").GetString());
        Assert.Single(reader.Requests); Assert.Equal(0, ai.ExtractionCalls);
        Assert.Contains(Sample.QuestionUrl, ai.Contexts[1].GetProperty("inaccessibleSources").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("correctIndex", JobResponse.From(job).Result!.ToJsonString());
        reader.BlockedStatus = null; job.Attempts++;
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Partial, job.Status); Assert.Single(await db.Questions.ToListAsync());
        Assert.Empty(JsonDocument.Parse(job.Result!).RootElement.GetProperty("sourceFailures").EnumerateArray());
    }
    private FoundExamQuestion[] PrepareDocumentQuestions(int count)
    {
        var questions = PrepareQuestions(count).Select(q => q with { QuestionUrl = "https://example.org/exam.pdf", AnswerUrl = "https://example.org/answers.pdf" }).ToArray();
        reader.Documents[questions[0].QuestionUrl] = Sample.Booklet + " " + string.Join("\n", questions.Select(q => $"{q.Number}. {q.Statement} A) Três B) Quatro"));
        reader.Documents[questions[0].AnswerUrl] = Sample.Booklet + " GABARITO DEFINITIVO " + string.Join(" ", questions.Select(q => $"{q.Number} B"));
        return questions;
    }
    private sealed class ImportUnitOfWork(StudyDbContext db) : IUnitOfWork
    {
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default) =>
            db.ExecuteInTransactionAsync(operation, ct);
        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            if (db.ChangeTracker.Entries<Question>().Any(e => e.State == EntityState.Added) && db.Questions.Count() >= 6)
                throw new InvalidOperationException("Interrupção sintética antes da sétima gravação.");
            return db.SaveChangesAsync(ct);
        }
    }
    [Fact]
    public async Task ResearchContinuesUntilTenDistinctVerifiedQuestionsAreSaved()
    {
        var topic = await Topic(first); var candidates = PrepareQuestions(10);
        ai.Batches.Enqueue(new([], candidates.Take(6).ToArray()));
        ai.Batches.Enqueue(new([], [candidates[0], ..candidates.Skip(6)]));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id, Status = JobStatus.Processing };
        db.Jobs.Add(job); await db.SaveChangesAsync();
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync());
        Assert.Equal(2, ai.SearchCalls);
        Assert.Equal(10, ai.Contexts[0].GetProperty("count").GetInt32());
        Assert.Equal(4, ai.Contexts[1].GetProperty("count").GetInt32());
        Assert.Equal(6, ai.Contexts[1].GetProperty("excluded").GetArrayLength());
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal(10, result.RootElement.GetProperty("imported").GetInt32());
        Assert.Equal(0, result.RootElement.GetProperty("missing").GetInt32());
        Assert.Equal(1, result.RootElement.GetProperty("duplicates").GetInt32());
        Assert.DoesNotContain("correctIndex", JobResponse.From(job).Result!.ToJsonString());
        Assert.All(await db.Questions.ToListAsync(), q => Assert.Equal(QuestionOrigin.PreviousExam, q.Origin));
    }
    [Fact]
    public async Task ResearchAcceptsLaterConfirmedEvidenceForAPreviouslyRejectedCandidate()
    {
        var topic = await Topic(first); var candidates = PrepareQuestions(10);
        ai.Batches.Enqueue(new([], [candidates[0] with { CorrectIndex = 0 }, ..candidates.Skip(1)]));
        ai.Batches.Enqueue(new([], [candidates[0]]));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id };
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync());
        Assert.Equal(2, ai.SearchCalls);
    }
    [Theory]
    [InlineData(15)][InlineData(50)]
    public async Task ResearchHonorsLargerPerTopicTargets(int count)
    {
        var topic = await Topic(first); var candidates = PrepareQuestions(count);
        foreach (var chunk in candidates.Chunk(10)) ai.Batches.Enqueue(new([], chunk));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id };
        await Search.Process(job, topic, first, default, count);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(count, await db.Questions.CountAsync());
        Assert.Equal((int)Math.Ceiling(count / 10d), ai.SearchCalls);
    }
    [Fact]
    public async Task InterruptedResearchResumesTheSameRoundAtTheFirstUnsavedCandidate()
    {
        var topic = await Topic(first); var candidates = PrepareQuestions(10);
        ai.Batches.Enqueue(new([], candidates)); reader.FailUrl = candidates[6].QuestionUrl;
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id, Status = JobStatus.Processing };
        db.Jobs.Add(job); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Search.Process(job, topic, first, default));
        Assert.Equal(6, await db.Questions.CountAsync());
        db.ChangeTracker.Clear(); job = await db.Jobs.SingleAsync(x => x.Id == job.Id); reader.FailUrl = null;
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync());
        Assert.Equal(1, ai.SearchCalls);
    }
    [Fact]
    public async Task ResearchReportsShortfallInsteadOfCompletingWithDuplicatesOrInvalidAnswers()
    {
        var topic = await Topic(first); var candidates = PrepareQuestions(2);
        for (var i = 0; i < 3; i++) ai.Batches.Enqueue(new([], [candidates[0], candidates[0], candidates[1] with { CorrectIndex = 0 }]));
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id };
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Partial, job.Status); Assert.Single(await db.Questions.ToListAsync()); Assert.Equal(3, ai.SearchCalls);
        using var result = JsonDocument.Parse(job.Result!);
        Assert.Equal(1, result.RootElement.GetProperty("imported").GetInt32());
        Assert.Equal(9, result.RootElement.GetProperty("missing").GetInt32());
        Assert.Contains("faltam 9", result.RootElement.GetProperty("message").GetString());
    }
    [Fact]
    public async Task FailedResearchResumesSavedProgressWithoutReimportingQuestions()
    {
        var topic = await Topic(first); var candidates = PrepareQuestions(10);
        ai.Batches.Enqueue(new([], candidates.Take(6).ToArray())); ai.FailSearchCall = 2;
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id, Status = JobStatus.Processing };
        db.Jobs.Add(job); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => Search.Process(job, topic, first, default));
        Assert.Equal(6, await db.Questions.CountAsync());
        db.ChangeTracker.Clear();
        job = await db.Jobs.SingleAsync(x => x.Id == job.Id);
        ai.FailSearchCall = null; ai.Batches.Enqueue(new([], candidates.Skip(6).ToArray()));
        await Search.Process(job, topic, first, default);
        Assert.Equal(JobStatus.Completed, job.Status); Assert.Equal(10, await db.Questions.CountAsync());
        Assert.Equal(4, ai.Contexts.Last().GetProperty("count").GetInt32());
        Assert.Equal(10, JsonDocument.Parse(job.Result!).RootElement.GetProperty("imported").GetInt32());
    }
    private FoundExamQuestion[] PrepareQuestions(int count) => Enumerable.Range(1, count).Select(number => {
        var q = Sample with { Number = number, Statement = $"Questão sintética de matemática número {number}: quanto é dois mais dois?",
            QuestionUrl = $"https://example.org/proof-{number}.pdf", AnswerUrl = $"https://example.org/answers-{number}.pdf" };
        reader.Documents[q.QuestionUrl] = $"{q.Booklet} {q.Statement} A) Três B) Quatro";
        reader.Documents[q.AnswerUrl] = $"{q.Booklet} GABARITO DEFINITIVO {number} B";
        return q;
    }).ToArray();
    [Fact]
    public async Task RealQuestionImportRequiresDocumentEvidenceAndKeepsOfficialAnswerServerSide()
    {
        var topic = await Topic(first);
        var job = new BackgroundJob { UserId = "alice", Kind = JobKind.SearchSources, ContestId = first.Id };
        await Search.Process(job, topic, first, default);
        await Search.Process(job, topic, first, default);
        var q = await db.Questions.Include(x => x.Alternatives).SingleAsync();
        Assert.Equal(QuestionOrigin.PreviousExam, q.Origin); Assert.Equal(first.Id, q.ContestId);
        Assert.Equal("Quatro", q.Alternatives.Single(x => x.Id == q.CorrectAlternativeId).Text);
        Assert.Equal("https://example.org/answers.pdf", q.AnswerSourceUrl);
        Assert.Single(await db.ExamSources.ToListAsync());
        var studies = new StudyService(new StudyRepository(db), new QuestionRepository(db), Topics, db);
        var session = await studies.Start("alice", new([], QuestionOrigin.PreviousExam, 10, first.Id), default);
        Assert.Null(StudyService.View(session).Items[0].AnswerSourceUrl);
        var item = await studies.Answer("alice", session.Id, session.Items[0].Id, q.CorrectAlternativeId, default);
        Assert.True(item.IsCorrect); Assert.Equal(q.AnswerSourceUrl, StudyService.ItemView(item).AnswerSourceUrl);
    }
    [Theory]
    [InlineData("bank")][InlineData("answer")][InlineData("preliminary")][InlineData("booklet")][InlineData("statement")][InlineData("annulled")]
    public void ConflictingOrUnconfirmedEvidenceIsRejected(string failure)
    {
        var q = Sample; var proof = Proof; var answers = Answers;
        switch(failure) {
            case "bank": q = q with { Board = "Outra banca" }; break;
            case "answer": q = q with { CorrectIndex = 0 }; break;
            case "preliminary": answers = answers.Replace("DEFINITIVO", "PRELIMINAR"); break;
            case "booklet": q = q with { Booklet = "Outro caderno" }; break;
            case "statement": q = q with { Statement = "Texto que não aparece na prova" }; break;
            case "annulled": answers = answers.Replace("1 B", "1 ANULADA"); break;
        }
        Assert.False(PreviousExamSearch.Verified(q, "Banca Fixture", proof, answers));
    }
    [Fact]
    public void ConsolidatedAnswerKeysWithAmbiguousQuestionNumbersAreNotImported()
    {
        var answers = Answers + " Outro cargo 1 B 2 C";
        Assert.False(PreviousExamSearch.Verified(Sample, "Banca Fixture", Proof, answers));
    }
    [Fact]
    public async Task SearchWithoutContestCannotFallBackToFindingOnlyLinks()
    {
        var legacy = await Topics.Create("alice", new("Tema sem concurso", null, null), default);
        var error = await Assert.ThrowsAsync<AppException>(() => Workflows.RequestSearch("alice", new(legacy.Id, "Banca Fixture"), default));
        Assert.Equal(400, error.Status);
        Assert.Empty(await db.Jobs.ToListAsync());
    }
    [Theory]
    [InlineData("127.0.0.1",false)][InlineData("10.1.2.3",false)][InlineData("172.20.0.1",false)]
    [InlineData("192.168.1.1",false)][InlineData("169.254.169.254",false)][InlineData("100.64.0.1",false)]
    [InlineData("::1",false)][InlineData("fd00::1",false)][InlineData("::ffff:127.0.0.1",false)]
    [InlineData("8.8.8.8",true)][InlineData("2606:4700:4700::1111",true)]
    public void SourceReaderRejectsLocalAndPrivateDestinations(string address, bool allowed) =>
        Assert.Equal(allowed, PublicExamSourceReader.IsPublic(IPAddress.Parse(address)));
    [Fact]
    public void SourceDomainsDoNotAcceptLookalikeHostsCredentialsOrPrivateHttp()
    {
        Assert.True(SourceDomainRules.Allows("https://documento.vunesp.com.br/prova.pdf", ["vunesp.com.br"]));
        foreach (var url in new[] { "https://vunesp.com.br.evil.org/a", "https://evilvunesp.com.br/a", "http://vunesp.com.br/a", "https://a:b@vunesp.com.br/a" })
            Assert.False(SourceDomainRules.Allows(url, ["vunesp.com.br"]));
    }
    private static FoundExamQuestion Sample => new("Questão sintética: quanto é dois mais dois?", ["Três", "Quatro"], 1, 1,
        "Caderno Fixture 2025", "Banca Fixture", "Concurso fonte", "Cargo", 2025, "https://example.org/proof.pdf", "https://example.org/answers.pdf");
    private const string Proof = "Caderno Fixture 2025. Questão sintética: quanto é dois mais dois? A) Três B) Quatro";
    private const string Answers = "Caderno Fixture 2025 GABARITO DEFINITIVO 1 B 2 A";
    private sealed class SourceReader : IPublicExamSourceReader {
        public Dictionary<string, string> Documents { get; } = [];
        public Dictionary<string, PublicExamDocument> RichDocuments { get; } = [];
        public List<string> Requests { get; } = [];
        public string? FailUrl { get; set; }
        public int? BlockedStatus { get; set; }
        public async Task<PublicExamDocument> ReadDocument(string url, IReadOnlyCollection<string> domains, CancellationToken ct)
        { Requests.Add(url);
          if (BlockedStatus is { } status) throw new ExamSourceAccessException("access_denied", status, "Acesso negado pela fonte.");
          return RichDocuments.TryGetValue(url, out var rich) ? rich : new(url, await Read(url, domains, ct), []); }
        public Task<string> Read(string url, IReadOnlyCollection<string> domains, CancellationToken ct) => url == FailUrl
            ? throw new InvalidOperationException("Interrupção sintética durante a conferência.")
            : Task.FromResult(Documents.TryGetValue(url, out var document) ? document : url.Contains("answers") ? Answers : Proof);
    }
    private sealed class FakeAi : IAiClient
    {
        public bool Analysis { get; set; }
        public Queue<PreviousExamResult> Batches { get; } = new();
        public Queue<ExtractedExamQuestions> Extractions { get; } = new();
        public Queue<LocatedExamDocuments> Selections { get; } = new();
        public List<JsonElement> ExtractionContexts { get; } = [];
        public int ExtractionCalls { get; private set; }
        public List<JsonElement> Contexts { get; } = [];
        public int SearchCalls { get; private set; }
        public int? FailSearchCall { get; set; }
        public string ExpectedDomain { get; set; } = "example.org";
        public bool Configured => true; public string Model => "fixture-model"; public IReadOnlyCollection<string> AllowedSourceDomains => [];
        public Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false, IReadOnlyCollection<string>? searchDomains = null)
        {
            if (Analysis && typeof(T) == typeof(NoticeScopeReview)) return Task.FromResult((T)(object)new NoticeScopeReview(true, [0]));
            if (Analysis) return Task.FromResult((T)(object)new NoticeAnalysis("Concurso um", "Banca Fixture", ["Cargo um"], [new("Matemática", "Básico", 1, "Matemática")]));
            if (typeof(T) == typeof(ExtractedExamQuestions)) { Assert.False(search); ExtractionCalls++; ExtractionContexts.Add(JsonSerializer.SerializeToElement(data)); return Task.FromResult((T)(object)(Extractions.Count > 0 ? Extractions.Dequeue() : new ExtractedExamQuestions([]))); }
            if (typeof(T) == typeof(LocatedExamDocuments)) { Assert.False(search); return Task.FromResult((T)(object)(Selections.Count > 0 ? Selections.Dequeue() : new LocatedExamDocuments("", ""))); }
            SearchCalls++; Contexts.Add(JsonSerializer.SerializeToElement(data));
            if (SearchCalls == FailSearchCall) throw new AppException(503, "Falha sintética de pesquisa.");
            Assert.True(search); Assert.Contains(ExpectedDomain, searchDomains!);
            return Task.FromResult((T)(object)(Batches.Count > 0 ? Batches.Dequeue() : new PreviousExamResult([new("Prova fixture", Sample.QuestionUrl, Sample.AnswerUrl)], [Sample])));
        }
    }
    private sealed class Files : INoticeFileStorage {
        public Task<Stream> OpenReadAsync(string path, CancellationToken ct) => Task.FromResult<Stream>(new MemoryStream());
        public Task SaveAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string path, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Pdf : IPdfTextExtractor { public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream stream, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PdfPageText>>([new(1, string.Concat(Enumerable.Repeat("Matemática. Conteúdo sintético do edital. ", 5)))]); }
    public sealed class SqliteDateModel(ModelCustomizerDependencies dependencies) : ModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetProperties())
                .Where(p => p.ClrType == typeof(DateTimeOffset) || p.ClrType == typeof(DateTimeOffset?)))
                property.SetValueConverter(new ValueConverter<DateTimeOffset, long>(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero)));
        }
    }
}
