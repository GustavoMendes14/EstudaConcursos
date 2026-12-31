using System.Globalization;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;

namespace EstudaConcursos.Application;

public sealed class ReportingService(IReportingQueries queries, TimeProvider? clock = null)
{
    private TimeProvider Clock => clock ?? TimeProvider.System;

    public async Task<DashboardResponse> Dashboard(string userId, CancellationToken ct, Guid? contestId = null)
    {
        var totals = await queries.GetTotalsAsync(userId, ct, contestId);
        var dataset = await queries.GetReportingDatasetAsync(userId, ct, contestId);
        var now = Clock.GetUtcNow();
        var statuses = EvaluateAvailableQuestions(dataset.AvailableQuestions, dataset.Attempts, null, now);
        var counts = SpacedRepetitionRules.Summarize(statuses.Select(x => new StudyCandidateStatus(x.Question.QuestionId, x.Status)).ToArray());

        var topicsById = dataset.Topics.ToDictionary(t => t.Id);
        var weakest = AggregateTopics(dataset.Attempts, topicsById, [], [])
            .Take(5)
            .Select(t => new WeakTopicSummary(t.TopicId, t.TopicName, t.ParentTopicName, t.Answered, t.Correct, t.Wrong, t.Accuracy))
            .ToArray();

        return new(
            totals.Topics,
            totals.Questions,
            totals.Answered,
            totals.Correct,
            Accuracy(totals.Answered, totals.Correct),
            totals.RecentSessions,
            counts.Unanswered,
            counts.WrongAnswers,
            counts.DueForReview,
            weakest);
    }

    public Task<PageResponse<SessionSummary>> History(string userId, int? page, CancellationToken ct, Guid? contestId = null) =>
        queries.GetHistoryAsync(userId, Math.Clamp(page ?? 1, 1, 100000), ct, contestId);

    public async Task<PerformanceReportResponse> Performance(
        string userId,
        string? period,
        QuestionOrigin? origin,
        int? tzOffsetMinutes,
        CancellationToken ct,
        Guid? contestId = null)
    {
        var normalizedPeriod = string.IsNullOrWhiteSpace(period) ? "30d" : period.Trim().ToLowerInvariant();
        var periodDays = normalizedPeriod switch
        {
            "7d" => 7,
            "30d" => 30,
            "90d" => 90,
            "all" => (int?)null,
            _ => throw new AppException(400, "Período inválido. Use 7d, 30d, 90d ou all.")
        };
        if (origin.HasValue && !Enum.IsDefined(origin.Value))
            throw new AppException(400, "Origem das questões inválida.");
        var offset = tzOffsetMinutes ?? 0;
        if (offset is < -840 or > 840)
            throw new AppException(400, "Deslocamento de fuso horário inválido.");

        var dataset = await queries.GetReportingDatasetAsync(userId, ct, contestId);
        var now = Clock.GetUtcNow();
        var localToday = LocalDate(now, offset);
        DateOnly? cutoff = periodDays.HasValue ? localToday.AddDays(-(periodDays.Value - 1)) : null;

        var periodAttempts = dataset.Attempts
            .Select(a => (Attempt: a, Date: LocalDate(a.AnsweredAt, offset)))
            .Where(x => !cutoff.HasValue || x.Date >= cutoff.Value)
            .ToArray();

        // ByOrigin always reflects both origins in the selected contest & period
        var byOrigin = new[] { QuestionOrigin.PreviousExam, QuestionOrigin.AiGenerated }
            .Select(o =>
            {
                var matching = periodAttempts.Where(x => x.Attempt.Origin == o).ToArray();
                var answered = matching.Length;
                var correct = matching.Count(x => x.Attempt.IsCorrect);
                return new OriginPerformanceSummary(o, answered, correct, answered - correct, Accuracy(answered, correct));
            })
            .ToArray();

        var filteredAttempts = origin.HasValue
            ? periodAttempts.Where(x => x.Attempt.Origin == origin.Value).ToArray()
            : periodAttempts;

        var totalAnswered = filteredAttempts.Length;
        var totalCorrect = filteredAttempts.Count(x => x.Attempt.IsCorrect);
        var totalWrong = totalAnswered - totalCorrect;

        // Actionable counts use all training attempts in the contest for available questions matching origin
        var evaluated = EvaluateAvailableQuestions(dataset.AvailableQuestions, dataset.Attempts, origin, now);
        var actionable = SpacedRepetitionRules.Summarize(evaluated.Select(x => new StudyCandidateStatus(x.Question.QuestionId, x.Status)).ToArray());

        var wrongByTopic = new Dictionary<Guid, int>();
        var dueByTopic = new Dictionary<Guid, int>();
        foreach (var (question, status) in evaluated)
        {
            foreach (var topicId in question.TopicIds.Distinct())
            {
                if (status.InWrongNotebook)
                    wrongByTopic[topicId] = wrongByTopic.GetValueOrDefault(topicId) + 1;
                if (status.IsDueForReview)
                    dueByTopic[topicId] = dueByTopic.GetValueOrDefault(topicId) + 1;
            }
        }

        var topicsById = dataset.Topics.ToDictionary(t => t.Id);
        var topicItems = AggregateTopics(
            filteredAttempts.Select(x => x.Attempt).ToArray(),
            topicsById,
            wrongByTopic,
            dueByTopic);

        var timeline = filteredAttempts
            .GroupBy(x => x.Date)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var answered = g.Count();
                var correct = g.Count(x => x.Attempt.IsCorrect);
                return new PerformanceTimelinePoint(
                    g.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    answered,
                    correct,
                    answered - correct,
                    Accuracy(answered, correct));
            })
            .ToArray();

        var summary = new PerformanceSummary(
            totalAnswered,
            totalCorrect,
            totalWrong,
            Accuracy(totalAnswered, totalCorrect),
            byOrigin,
            actionable.WrongAnswers,
            actionable.DueForReview);

        return new(normalizedPeriod, origin, contestId, summary, topicItems, timeline);
    }

    private static IReadOnlyList<(ReportingAvailableQuestion Question, QuestionReviewStatus Status)> EvaluateAvailableQuestions(
        IReadOnlyList<ReportingAvailableQuestion> available,
        IReadOnlyList<ReportingAttemptSnapshot> attempts,
        QuestionOrigin? origin,
        DateTimeOffset now)
    {
        var byQuestion = attempts.GroupBy(a => a.QuestionId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<QuestionAttemptFact>)g.Select(a => new QuestionAttemptFact(a.IsCorrect, a.AnsweredAt, a.ItemId)).ToArray());

        return available
            .Where(q => !origin.HasValue || q.Origin == origin.Value)
            .Select(q => (q, SpacedRepetitionRules.Evaluate(byQuestion.TryGetValue(q.QuestionId, out var list) ? list : [], now)))
            .ToArray();
    }

    private static IReadOnlyList<TopicPerformanceItem> AggregateTopics(
        IReadOnlyList<ReportingAttemptSnapshot> attempts,
        Dictionary<Guid, ReportingTopicInfo> topicsById,
        Dictionary<Guid, int> wrongByTopic,
        Dictionary<Guid, int> dueByTopic)
    {
        var stats = new Dictionary<Guid, (int Answered, int Correct)>();
        foreach (var attempt in attempts)
        {
            foreach (var topicId in attempt.TopicIds.Distinct())
            {
                if (!topicsById.ContainsKey(topicId)) continue;
                var current = stats.GetValueOrDefault(topicId);
                stats[topicId] = (current.Answered + 1, current.Correct + (attempt.IsCorrect ? 1 : 0));
            }
        }

        return stats.Select(kvp =>
        {
            var topic = topicsById[kvp.Key];
            string? parentName = topic.ParentId.HasValue && topicsById.TryGetValue(topic.ParentId.Value, out var parent)
                ? parent.Name
                : null;
            var answered = kvp.Value.Answered;
            var correct = kvp.Value.Correct;
            var wrong = answered - correct;
            return new TopicPerformanceItem(
                topic.Id,
                topic.Name,
                parentName,
                answered,
                correct,
                wrong,
                Accuracy(answered, correct),
                wrongByTopic.GetValueOrDefault(topic.Id),
                dueByTopic.GetValueOrDefault(topic.Id));
        })
        .OrderBy(t => t.Accuracy)
        .ThenByDescending(t => t.Wrong)
        .ThenByDescending(t => t.Answered)
        .ThenBy(t => t.TopicName, StringComparer.OrdinalIgnoreCase)
        .ToArray();
    }

    private static DateOnly LocalDate(DateTimeOffset timestamp, int offsetMinutes) =>
        DateOnly.FromDateTime(timestamp.UtcDateTime.AddMinutes(offsetMinutes).Date);

    private static double Accuracy(int answered, int correct) =>
        answered == 0 ? 0 : Math.Round(100.0 * correct / answered, 1);
}
