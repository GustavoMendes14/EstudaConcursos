using EstudaConcursos.Domain;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class SpacedRepetitionRulesTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EvaluateReturnsUnansweredWhenNoAttempts()
    {
        var status = SpacedRepetitionRules.Evaluate([], BaseTime);

        Assert.Equal(0, status.AttemptCount);
        Assert.Equal(0, status.WrongCount);
        Assert.Null(status.LastAnsweredAt);
        Assert.Null(status.LastWasCorrect);
        Assert.Equal(0, status.ConsecutiveCorrect);
        Assert.Equal(0, status.IntervalDays);
        Assert.Null(status.NextReviewAt);
        Assert.True(status.IsUnanswered);
        Assert.False(status.InWrongNotebook);
        Assert.False(status.IsDueForReview);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 3)]
    [InlineData(3, 7)]
    [InlineData(4, 15)]
    [InlineData(5, 30)]
    [InlineData(8, 30)]
    public void EvaluateComputesIntervalDaysFromConsecutiveCorrectStreak(int streak, int expectedDays)
    {
        var attempts = Enumerable.Range(0, streak)
            .Select(i => new QuestionAttemptFact(true, BaseTime.AddHours(i), Guid.NewGuid()))
            .ToArray();
        var last = attempts[^1].AnsweredAt;
        var dueAt = last.AddDays(expectedDays);

        var beforeDue = SpacedRepetitionRules.Evaluate(attempts, dueAt.AddSeconds(-1));
        Assert.Equal(streak, beforeDue.AttemptCount);
        Assert.Equal(0, beforeDue.WrongCount);
        Assert.Equal(streak, beforeDue.ConsecutiveCorrect);
        Assert.Equal(expectedDays, beforeDue.IntervalDays);
        Assert.Equal(dueAt, beforeDue.NextReviewAt);
        Assert.False(beforeDue.IsUnanswered);
        Assert.False(beforeDue.InWrongNotebook);
        Assert.False(beforeDue.IsDueForReview);

        var atDue = SpacedRepetitionRules.Evaluate(attempts, dueAt);
        Assert.True(atDue.IsDueForReview);
    }

    [Fact]
    public void EvaluatePlacesLatestMistakeInWrongNotebookAndClearsAfterCorrectAnswer()
    {
        var olderCorrect = new QuestionAttemptFact(true, BaseTime.AddDays(-5), Guid.NewGuid());
        var recentWrong = new QuestionAttemptFact(false, BaseTime.AddDays(-2), Guid.NewGuid());

        var wrongStatus = SpacedRepetitionRules.Evaluate([olderCorrect, recentWrong], BaseTime);
        Assert.Equal(2, wrongStatus.AttemptCount);
        Assert.Equal(1, wrongStatus.WrongCount);
        Assert.Equal(recentWrong.AnsweredAt, wrongStatus.LastAnsweredAt);
        Assert.False(wrongStatus.LastWasCorrect);
        Assert.Equal(0, wrongStatus.ConsecutiveCorrect);
        Assert.Equal(0, wrongStatus.IntervalDays);
        Assert.Equal(recentWrong.AnsweredAt, wrongStatus.NextReviewAt);
        Assert.True(wrongStatus.InWrongNotebook);
        Assert.True(wrongStatus.IsDueForReview);

        // Unordered input: chronological sort must put newer correct answer last
        var newerCorrect = new QuestionAttemptFact(true, BaseTime.AddDays(-1), Guid.NewGuid());
        var recovered = SpacedRepetitionRules.Evaluate([newerCorrect, recentWrong], BaseTime.AddHours(-1));
        Assert.Equal(2, recovered.AttemptCount);
        Assert.Equal(1, recovered.WrongCount);
        Assert.Equal(newerCorrect.AnsweredAt, recovered.LastAnsweredAt);
        Assert.True(recovered.LastWasCorrect);
        Assert.Equal(1, recovered.ConsecutiveCorrect);
        Assert.Equal(1, recovered.IntervalDays);
        Assert.Equal(newerCorrect.AnsweredAt.AddDays(1), recovered.NextReviewAt);
        Assert.False(recovered.InWrongNotebook);
        Assert.False(recovered.IsDueForReview);
    }

    [Fact]
    public void OrderForModeSortsWrongAnswersByOldestMistakeAndSpacedReviewByErrorsThenMostOverdue()
    {
        var now = BaseTime;
        var unansweredId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var wrongOlderId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var wrongNewerId = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var dueVeryOverdueId = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var dueSlightlyOverdueLowStreakId = Guid.Parse("00000000-0000-0000-0000-000000000005");
        var dueSlightlyOverdueHighStreakId = Guid.Parse("00000000-0000-0000-0000-000000000006");
        var futureId = Guid.Parse("00000000-0000-0000-0000-000000000007");

        var candidates = new StudyCandidateStatus[]
        {
            new(unansweredId, SpacedRepetitionRules.Evaluate([], now)),
            new(wrongNewerId, SpacedRepetitionRules.Evaluate([new(false, now.AddHours(-1), Guid.NewGuid())], now)),
            new(wrongOlderId, SpacedRepetitionRules.Evaluate([new(false, now.AddDays(-3), Guid.NewGuid())], now)),
            new(dueVeryOverdueId, SpacedRepetitionRules.Evaluate([new(true, now.AddDays(-10), Guid.NewGuid())], now)),
            new(dueSlightlyOverdueHighStreakId, SpacedRepetitionRules.Evaluate([
                new(true, now.AddDays(-6), Guid.NewGuid()),
                new(true, now.AddDays(-4), Guid.NewGuid())
            ], now)),
            new(dueSlightlyOverdueLowStreakId, SpacedRepetitionRules.Evaluate([new(true, now.AddDays(-2), Guid.NewGuid())], now)),
            new(futureId, SpacedRepetitionRules.Evaluate([new(true, now.AddHours(-6), Guid.NewGuid())], now)),
        };

        var wrongOrder = SpacedRepetitionRules.OrderForMode(candidates, StudySelectionMode.WrongAnswers);
        Assert.Equal([wrongOlderId, wrongNewerId], wrongOrder);

        var spacedOrder = SpacedRepetitionRules.OrderForMode(candidates, StudySelectionMode.SpacedReview);
        Assert.Equal([
            wrongOlderId,
            wrongNewerId,
            dueVeryOverdueId,
            dueSlightlyOverdueLowStreakId,
            dueSlightlyOverdueHighStreakId
        ], spacedOrder);
    }

    [Fact]
    public void SummarizeCountsAllModesAccurately()
    {
        var now = BaseTime;
        var candidates = new StudyCandidateStatus[]
        {
            new(Guid.NewGuid(), SpacedRepetitionRules.Evaluate([], now)),
            new(Guid.NewGuid(), SpacedRepetitionRules.Evaluate([new(false, now.AddMinutes(-10), Guid.NewGuid())], now)),
            new(Guid.NewGuid(), SpacedRepetitionRules.Evaluate([new(true, now.AddDays(-2), Guid.NewGuid())], now)),
            new(Guid.NewGuid(), SpacedRepetitionRules.Evaluate([new(true, now.AddHours(-3), Guid.NewGuid())], now)),
        };

        var summary = SpacedRepetitionRules.Summarize(candidates);
        Assert.Equal(4, summary.TotalAvailable);
        Assert.Equal(1, summary.Unanswered);
        Assert.Equal(1, summary.WrongAnswers);
        Assert.Equal(2, summary.DueForReview);
    }
}
