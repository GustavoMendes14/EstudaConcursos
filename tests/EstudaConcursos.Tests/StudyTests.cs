using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Domain;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class StudyTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private StudyDbContext db = null!;
    private TopicService CreateTopics() => new(new TopicRepository(db), db);
    private QuestionService CreateQuestions() => new(new QuestionRepository(db), new TopicRepository(db), db);
    private StudyService CreateStudy() => new(new StudyRepository(db), new QuestionRepository(db), CreateTopics(), db);
    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new StudyDbContext(new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = "alice", UserName = "alice", NormalizedUserName = "ALICE" },
            new User { Id = "bob", UserName = "bob", NormalizedUserName = "BOB" });
        await db.SaveChangesAsync();
    }
    public async Task DisposeAsync()
    {
        await db.DisposeAsync();
        await connection.DisposeAsync();
    }
    [Theory]
    [InlineData("  Direito  Constitucional ", "DIREITO CONSTITUCIONAL")]
    [InlineData("Administração Pública", "ADMINISTRACAO PUBLICA")]
    public void NormalizeNames(string input, string expected) => Assert.Equal(expected, StudyRules.Normalize(input));
    [Fact]
    public async Task TopicsAreReusedPerOwnerAndParent()
    {
        var service = CreateTopics();
        var root = await service.Create("alice", new("Administração", null), default);
        var same = await service.Create("alice", new("  ADMINISTRACAO ", null), default);
        var otherOwner = await service.Create("bob", new("Administração", null), default);
        var child = await service.Create("alice", new("Administração", root.Id), default);
        Assert.Equal(root.Id, same.Id);
        Assert.NotEqual(root.Id, otherOwner.Id);
        Assert.NotEqual(root.Id, child.Id);
        var error = await Assert.ThrowsAsync<AppException>(() => service.Create("bob", new("Filho", root.Id), default));
        Assert.Equal(404, error.Status);
    }
    private async Task<(Question Question, Topic Topic)> FixtureQuestion()
    {
        var topic = await CreateTopics().Create("alice", new("Raciocínio lógico", null), default);
        var question = await CreateQuestions().Save("alice", "Questão sintética de teste: quanto é dois mais dois?",
            ["Três", "Quatro", "Cinco"], 1, [topic.Id], QuestionOrigin.AiGenerated,
            "Fixture de teste", "", "", null, null, null, "fake-test-model", "Dados somente de teste.", default);
        return (question, topic);
    }
    [Fact]
    public async Task CorrectionIsPersistentAndDuplicateAnswersAreIdempotent()
    {
        var (question, topic) = await FixtureQuestion();
        var service = CreateStudy();
        var session = await service.Start("alice", new([topic.Id], null, 10), default);
        Assert.Single(session.Items);
        var item = session.Items.Single();
        var choice = question.CorrectAlternativeId;
        var first = await service.Answer("alice", session.Id, item.Id, choice, default);
        var repeated = await service.Answer("alice", session.Id, item.Id, choice, default);
        Assert.True(first.IsCorrect);
        Assert.Equal(first.AnsweredAt, repeated.AnsweredAt);
        var wrong = question.Alternatives.First(a => a.Id != choice).Id;
        var locked = await Assert.ThrowsAsync<AppException>(() => service.Answer("alice", session.Id, item.Id, wrong, default));
        Assert.Equal(409, locked.Status);
        Assert.Single(await db.StudyItems.Where(i => i.AnsweredAt != null).ToListAsync());
    }
    [Fact]
    public async Task SnapshotSurvivesChangesAndAnswerIsHiddenUntilSubmission()
    {
        var (question, topic) = await FixtureQuestion();
        var service = CreateStudy();
        var session = await service.Start("alice", new([topic.Id], null, 1), default);
        var item = session.Items.Single();
        using var before = JsonDocument.Parse(JsonSerializer.Serialize(StudyService.ItemView(item)));
        Assert.Equal(JsonValueKind.Null, before.RootElement.GetProperty("CorrectAlternativeId").ValueKind);
        Assert.Equal(JsonValueKind.Null, before.RootElement.GetProperty("PreparedExplanation").ValueKind);
        Assert.DoesNotContain(question.Rationale!, before.RootElement.GetRawText());
        var original = question.CorrectAlternativeId;
        var originalExplanation = question.Rationale;
        question.CorrectAlternativeId = question.Alternatives.First(a => a.Id != original).Id;
        question.Statement = "Enunciado alterado depois da sessão.";
        question.Rationale = "Explicação alterada depois da sessão.";
        await db.SaveChangesAsync();
        var saved = await service.Answer("alice", session.Id, item.Id, original, default);
        Assert.True(saved.IsCorrect);
        Assert.Contains("dois mais dois", QuestionSnapshot.Parse(saved.Snapshot).Statement);
        Assert.Equal(originalExplanation, StudyService.ItemView(saved).PreparedExplanation);
        Assert.Equal("fake-test-model", QuestionSnapshot.Parse(saved.Snapshot).Model);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreparedExplanationAppearsAfterCorrectOrWrongAnswerAndSurvivesReload(bool correct)
    {
        var (question, topic) = await FixtureQuestion();
        var service = CreateStudy();
        var session = await service.Start("alice", new([topic.Id], null, 1), default);
        var item = session.Items.Single();
        Assert.Null(StudyService.ItemView(item).PreparedExplanation);
        var choice = correct ? question.CorrectAlternativeId : question.Alternatives.First(a => a.Id != question.CorrectAlternativeId).Id;
        var saved = StudyService.ItemView(await service.Answer("alice", session.Id, item.Id, choice, default));
        Assert.Equal(correct, saved.IsCorrect);
        Assert.Equal(question.Rationale, saved.PreparedExplanation);
        Assert.Null(saved.Explanation);
        db.ChangeTracker.Clear();
        var loaded = StudyService.View(await CreateStudy().Get("alice", session.Id, default));
        Assert.Equal(question.Rationale, loaded.Items[0].PreparedExplanation);
    }
    [Fact]
    public async Task LegacySnapshotWithoutPreparedExplanationRemainsReadable()
    {
        var (question, topic) = await FixtureQuestion();
        var service = CreateStudy();
        var session = await service.Start("alice", new([topic.Id], null, 1), default);
        session.Items[0].Snapshot = (QuestionSnapshot.From(question) with { Rationale = null }).Serialize();
        await db.SaveChangesAsync();
        var saved = await service.Answer("alice", session.Id, session.Items[0].Id, question.CorrectAlternativeId, default);
        Assert.True(saved.IsCorrect);
        Assert.Null(StudyService.ItemView(saved).PreparedExplanation);
    }
    [Fact]
    public async Task SessionsAndAnswersBelongToTheirOwner()
    {
        var (question, topic) = await FixtureQuestion();
        var service = CreateStudy();
        var session = await service.Start("alice", new([topic.Id], null, 1), default);
        var read = await Assert.ThrowsAsync<AppException>(() => service.Get("bob", session.Id, default));
        Assert.Equal(404, read.Status);
        var write = await Assert.ThrowsAsync<AppException>(() => service.Answer("bob", session.Id, session.Items[0].Id, question.CorrectAlternativeId, default));
        Assert.Equal(404, write.Status);
    }
    [Fact]
    public async Task OriginFilterAndInvalidAlternativesAreEnforced()
    {
        var (_, topic) = await FixtureQuestion();
        var service = CreateStudy();
        var empty = await Assert.ThrowsAsync<AppException>(() => service.Start("alice", new([topic.Id], QuestionOrigin.PreviousExam, 10), default));
        Assert.Equal(409, empty.Status);
        var session = await service.Start("alice", new([topic.Id], QuestionOrigin.AiGenerated, 10), default);
        var invalid = await Assert.ThrowsAsync<AppException>(() => service.Answer("alice", session.Id, session.Items[0].Id, Guid.NewGuid(), default));
        Assert.Equal(400, invalid.Status);
        Assert.Null((await service.Get("alice", session.Id, default)).Items[0].AnsweredAt);
    }

    [Fact]
    public async Task RandomSelectionKeepsCompleteAlternativesWithoutRepeatingQuestions()
    {
        var topic = await CreateTopics().Create("alice", new("Matemática", null), default);
        for (var n = 0; n < 8; n++)
            await CreateQuestions().Save("alice", $"Questão sintética número {n}: escolha a alternativa indicada.",
                ["Alternativa um", "Alternativa dois", "Alternativa três"], 1, [topic.Id], QuestionOrigin.AiGenerated,
                "Fixture", "", "", null, null, null, "fake-test-model", "Somente teste.", default);
        var session = await CreateStudy().Start("alice", new([topic.Id], null, 3), default);
        Assert.Equal(3, session.Items.Count);
        Assert.Equal(3, session.Items.Select(x => x.QuestionId).Distinct().Count());
        foreach (var item in session.Items)
        {
            var snapshot = QuestionSnapshot.Parse(item.Snapshot);
            Assert.Equal(3, snapshot.Alternatives.Count);
            Assert.Contains(snapshot.Alternatives, x => x.Id == snapshot.CorrectAlternativeId);
        }
    }
}
