using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed record StartSessionInput(Guid[] TopicIds, QuestionOrigin? Origin, int Count = 10, Guid? ContestId = null,
    StudySelectionMode Mode = StudySelectionMode.Random);
public sealed record StudyModeSummaryResponse(int TotalAvailable, int Unanswered, int WrongAnswers, int DueForReview);
public sealed record QuestionAttemptRow(Guid QuestionId, bool IsCorrect, DateTimeOffset AnsweredAt, Guid ItemId);
public sealed record AnswerInput(Guid AlternativeId);
public sealed record StudyItemResponse(Guid Id, Guid QuestionId, int Position, int Version,
    string Statement, QuestionOrigin Origin, string Board, string Exam, string Role, int? Year,
    string? SourceUrl, string? SourceReference, IReadOnlyList<OptionSnapshot> Alternatives,
    IReadOnlyList<Guid> TopicIds, Guid? SelectedAlternativeId, bool? IsCorrect, DateTimeOffset? AnsweredAt,
    string? Explanation, Guid? CorrectAlternativeId, Guid? ContestId = null, string? AnswerSourceUrl = null,
    string? PreparedExplanation = null);
public sealed record StudySessionResponse(Guid Id, DateTimeOffset CreatedAt, IReadOnlyList<StudyItemResponse> Items, Guid? ContestId = null);
public sealed record SessionSummary(Guid Id, DateTimeOffset CreatedAt, int Total, int Answered, int Correct);
public sealed record StudyTotals(int Topics, int Questions, int Answered, int Correct, IReadOnlyList<SessionSummary> RecentSessions);
public sealed record WeakTopicSummary(Guid TopicId, string TopicName, string? ParentTopicName, int Answered, int Correct, int Wrong, double Accuracy);
public sealed record DashboardResponse(int Topics, int Questions, int Answered, int Correct, double Accuracy,
    IReadOnlyList<SessionSummary> RecentSessions, int UnansweredCount = 0, int WrongNotebookCount = 0,
    int DueForReviewCount = 0, IReadOnlyList<WeakTopicSummary>? WeakestTopics = null);
public sealed record ExplanationResponse(string Explanation);
