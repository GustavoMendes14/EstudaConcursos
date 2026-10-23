using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed record ImportQuestionInput(string Statement, string[] Alternatives, int CorrectIndex,
    Guid[] TopicIds, string Board, string Exam, string Role, int? Year, string SourceUrl,
    string SourceReference, bool OfficialAnswerConfirmed, Guid? ContestId = null);
public sealed record ReportInput(string Reason);
public sealed record QuestionSummary(Guid Id, string Statement, QuestionOrigin Origin, string Board,
    string Exam, int? Year, string? SourceUrl, bool Available, Guid[] TopicIds, Guid? ContestId = null);
public sealed record PageResponse<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize = 20);
public sealed record IdResponse(Guid Id);
