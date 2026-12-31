using EstudaConcursos.Domain;

namespace EstudaConcursos.Application;

public sealed record OriginPerformanceSummary(
    QuestionOrigin Origin,
    int Answered,
    int Correct,
    int Wrong,
    double Accuracy);

public sealed record PerformanceSummary(
    int Answered,
    int Correct,
    int Wrong,
    double Accuracy,
    IReadOnlyList<OriginPerformanceSummary> ByOrigin,
    int WrongNotebookCount,
    int DueForReviewCount);

public sealed record TopicPerformanceItem(
    Guid TopicId,
    string TopicName,
    string? ParentTopicName,
    int Answered,
    int Correct,
    int Wrong,
    double Accuracy,
    int WrongNotebookCount,
    int DueForReviewCount);

public sealed record PerformanceTimelinePoint(
    string Date,
    int Answered,
    int Correct,
    int Wrong,
    double Accuracy);

public sealed record PerformanceReportResponse(
    string Period,
    QuestionOrigin? Origin,
    Guid? ContestId,
    PerformanceSummary Summary,
    IReadOnlyList<TopicPerformanceItem> Topics,
    IReadOnlyList<PerformanceTimelinePoint> Timeline);

public sealed record ReportingAttemptSnapshot(
    Guid ItemId,
    Guid QuestionId,
    bool IsCorrect,
    DateTimeOffset AnsweredAt,
    QuestionOrigin Origin,
    IReadOnlyList<Guid> TopicIds);

public sealed record ReportingAvailableQuestion(
    Guid QuestionId,
    QuestionOrigin Origin,
    IReadOnlyList<Guid> TopicIds);

public sealed record ReportingTopicInfo(Guid Id, string Name, Guid? ParentId);

public sealed record ReportingDataset(
    IReadOnlyList<ReportingTopicInfo> Topics,
    IReadOnlyList<ReportingAvailableQuestion> AvailableQuestions,
    IReadOnlyList<ReportingAttemptSnapshot> Attempts);
