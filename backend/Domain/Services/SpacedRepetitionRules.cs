namespace EstudaConcursos.Domain;

public sealed record QuestionAttemptFact(bool IsCorrect, DateTimeOffset AnsweredAt, Guid ItemId);

public sealed record QuestionReviewStatus(
    int AttemptCount,
    int WrongCount,
    DateTimeOffset? LastAnsweredAt,
    bool? LastWasCorrect,
    int ConsecutiveCorrect,
    int IntervalDays,
    DateTimeOffset? NextReviewAt,
    bool IsUnanswered,
    bool InWrongNotebook,
    bool IsDueForReview);

public sealed record StudyCandidateStatus(Guid QuestionId, QuestionReviewStatus Status);

public sealed record StudyModeCounts(int TotalAvailable, int Unanswered, int WrongAnswers, int DueForReview);

public static class SpacedRepetitionRules
{
    public static QuestionReviewStatus Evaluate(IReadOnlyList<QuestionAttemptFact> attempts, DateTimeOffset now)
    {
        if (attempts.Count == 0)
            return new(0, 0, null, null, 0, 0, null, true, false, false);

        var ordered = attempts.OrderBy(a => a.AnsweredAt).ThenBy(a => a.ItemId).ToArray();
        var wrongCount = ordered.Count(a => !a.IsCorrect);
        var last = ordered[^1];
        var consecutive = 0;
        for (var i = ordered.Length - 1; i >= 0 && ordered[i].IsCorrect; i--)
            consecutive++;

        var intervalDays = consecutive switch
        {
            0 => 0,
            1 => 1,
            2 => 3,
            3 => 7,
            4 => 15,
            _ => 30
        };
        var nextReviewAt = last.AnsweredAt.AddDays(intervalDays);
        var inWrongNotebook = !last.IsCorrect;
        var isDue = nextReviewAt <= now;

        return new(
            ordered.Length,
            wrongCount,
            last.AnsweredAt,
            last.IsCorrect,
            consecutive,
            intervalDays,
            nextReviewAt,
            false,
            inWrongNotebook,
            isDue);
    }

    public static IReadOnlyList<Guid> OrderForMode(IReadOnlyList<StudyCandidateStatus> candidates, StudySelectionMode mode) => mode switch
    {
        StudySelectionMode.WrongAnswers => candidates
            .Where(c => c.Status.InWrongNotebook)
            .OrderBy(c => c.Status.LastAnsweredAt)
            .ThenBy(c => c.QuestionId)
            .Select(c => c.QuestionId)
            .ToArray(),
        StudySelectionMode.SpacedReview => candidates
            .Where(c => c.Status.IsDueForReview)
            .OrderByDescending(c => c.Status.InWrongNotebook)
            .ThenBy(c => c.Status.NextReviewAt)
            .ThenBy(c => c.Status.ConsecutiveCorrect)
            .ThenBy(c => c.QuestionId)
            .Select(c => c.QuestionId)
            .ToArray(),
        StudySelectionMode.Unanswered => candidates
            .Where(c => c.Status.IsUnanswered)
            .Select(c => c.QuestionId)
            .ToArray(),
        _ => candidates.Select(c => c.QuestionId).ToArray()
    };

    public static StudyModeCounts Summarize(IReadOnlyList<StudyCandidateStatus> candidates) => new(
        candidates.Count,
        candidates.Count(c => c.Status.IsUnanswered),
        candidates.Count(c => c.Status.InWrongNotebook),
        candidates.Count(c => c.Status.IsDueForReview));
}
