using System.Text.Json;
namespace EstudaConcursos.Domain;

public sealed record QuestionSnapshot(Guid Id, int Version, string Statement, QuestionOrigin Origin,
    string Board, string Exam, string Role, int? Year, string? SourceUrl, string? SourceReference,
    Guid CorrectAlternativeId, List<OptionSnapshot> Alternatives, List<Guid> TopicIds, Guid? ContestId = null, string? AnswerSourceUrl = null,
    string? Rationale = null, string? Model = null, string? PromptVersion = null)
{
    public static QuestionSnapshot From(Question q) => new(q.Id, q.Version, q.Statement, q.Origin,
        q.Board, q.Exam, q.Role, q.Year, q.SourceUrl, q.SourceReference, q.CorrectAlternativeId,
        q.Alternatives.OrderBy(x => x.Position).Select(x => new OptionSnapshot(x.Id, x.Position, x.Text)).ToList(),
        q.Topics.Select(x => x.TopicId).ToList(), q.ContestId, q.AnswerSourceUrl,
        q.Rationale, q.Model, q.Origin == QuestionOrigin.AiGenerated ? q.SourceReference : null);
    public string Serialize() => JsonSerializer.Serialize(this);
    public static QuestionSnapshot Parse(string json) => JsonSerializer.Deserialize<QuestionSnapshot>(json)!;
}
