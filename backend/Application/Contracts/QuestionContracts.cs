using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed record ImportQuestionInput(string Statement, string[] Alternatives, int CorrectIndex,
    Guid[] TopicIds, string Board, string Exam, string Role, int? Year, string SourceUrl,
    string SourceReference, bool OfficialAnswerConfirmed, Guid? ContestId = null);
public sealed record ReportInput(string Reason);
public sealed record QuestionSummary(Guid Id, string Statement, QuestionOrigin Origin, string Board,
    string Exam, int? Year, string? SourceUrl, bool Available, Guid[] TopicIds, Guid? ContestId = null,
    int Version = 1, int ReportCount = 0);
public sealed record QuestionListFilter(int? Page = null, Guid? ContestId = null, string? Query = null,
    Guid? TopicId = null, QuestionOrigin? Origin = null, string? Board = null, string? Status = null);
public sealed record QuestionBankSummaryResponse(int Total, int Available, int InReview,
    int PreviousExam, int AiGenerated, IReadOnlyList<string> Boards);
public sealed record QuestionReportResponse(Guid Id, string Reason, DateTimeOffset CreatedAt);
public sealed record QuestionDetailResponse(
    Guid Id,
    Guid? ContestId,
    int Version,
    bool Available,
    QuestionOrigin Origin,
    string Statement,
    IReadOnlyList<OptionSnapshot> Alternatives,
    int CorrectIndex,
    Guid CorrectAlternativeId,
    Guid[] TopicIds,
    string Board,
    string Exam,
    string Role,
    int? Year,
    string? SourceUrl,
    string? AnswerSourceUrl,
    string? SourceReference,
    string? Model,
    string? Rationale,
    DateTimeOffset CreatedAt,
    IReadOnlyList<QuestionReportResponse> Reports);
public sealed record UpdateQuestionInput(
    string Statement,
    string[] Alternatives,
    int CorrectIndex,
    Guid[] TopicIds,
    string Board,
    string Exam,
    string Role,
    int? Year,
    string? SourceUrl,
    string? SourceReference,
    string? Rationale,
    bool Available,
    bool OfficialAnswerConfirmed = false);
public sealed record SetQuestionAvailabilityInput(bool Available, bool OfficialAnswerConfirmed = false);
public sealed record PageResponse<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize = 20);
public sealed record IdResponse(Guid Id);
