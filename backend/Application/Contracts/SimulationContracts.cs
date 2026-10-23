using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed record SimulationSection(string Name, int Count, decimal Weight, Guid[] TopicIds, int Page = 0, string Evidence = "");
public sealed record SimulationPlan(int TotalQuestions, int DurationMinutes, SimulationSection[] Sections, string Notes = "");
public sealed record CreateSimulationInput(Guid ContestId, SimulationPlan? Plan = null);
public sealed record SimulationPartInput(Guid ContestId, int SectionIndex, int Offset, int Count, SimulationSection Section);
public sealed record SimulationPartResult(QuestionSnapshot[] Questions);
public sealed record SimulationSummary(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, int Total,
    string Status = "Pending");
public sealed record SimulationSectionScore(string Name, int Total, int Answered, int Correct, decimal Earned, decimal Maximum, string Feedback);
public sealed record SimulationResult(decimal Score, decimal Earned, decimal Maximum, int Correct, int Unanswered,
    IReadOnlyList<SimulationSectionScore> Sections, string Feedback);
public sealed record SimulationResponse(Guid Id, Guid? ContestId, SimulationPlan Plan, DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt, DateTimeOffset? Deadline, IReadOnlyList<StudyItemResponse> Items, SimulationResult? Result);
