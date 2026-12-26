using EstudaConcursos.Domain;

namespace EstudaConcursos.Application;

public sealed record GenerationReviewItem(int Index, bool Valid, int CorrectIndex, string ReasonCode);
public sealed record GenerationBatchReview(GenerationReviewItem[] Questions);
public sealed record GenerationRejectionSummary(string Code, string Message, int Count);
public sealed record GenerationPerformance(int GenerationCalls = 0, int ReviewCalls = 0,
    long GenerationMilliseconds = 0, long ReviewMilliseconds = 0,
    long GenerationInputCharacters = 0, long ReviewInputCharacters = 0);

public static class GenerationReview
{
    private static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string> {
        ["scope_mismatch"] = "Conteúdo fora do tema ou do programa do cargo.",
        ["insufficient_scope_evidence"] = "Evidência insuficiente para associar o conteúdo ao cargo.",
        ["incorrect_answer"] = "Gabarito divergente da resolução independente.",
        ["inconsistent_explanation"] = "Explicação incoerente com a questão ou o gabarito.",
        ["missing_explanation"] = "Explicação ausente ou incompleta.",
        ["ambiguous_question"] = "Enunciado ambíguo ou mais de uma resposta possível.",
        ["factual_error"] = "Inconsistência factual identificada na revisão.",
        ["semantic_duplicate"] = "Questão equivalente a outra já disponível.",
        ["invalid_structure"] = "Enunciado, alternativas ou metadados inválidos.",
        ["other"] = "Questão não aprovada pela revisão independente."
    };
    public static object Schema => AiSchema.Object(("questions", AiSchema.Array(AiSchema.Object(
        ("index", AiSchema.Integer), ("valid", AiSchema.Boolean), ("correctIndex", AiSchema.Integer),
        ("reasonCode", new { type = "string", @enum = Reasons.Keys.Append("approved").ToArray() })))));
    public static string SafeCode(string? code) => code is not null && Reasons.ContainsKey(code) ? code : "other";
    public static string Message(string code) => Reasons[SafeCode(code)];
    public static string? StructuralIssue(GeneratedQuestion question)
    {
        if (string.IsNullOrWhiteSpace(question.Rationale) || question.Rationale.Trim().Length is < 10 or > 20000)
            return "missing_explanation";
        if (string.IsNullOrWhiteSpace(question.Statement) || question.Statement.Trim().Length is < 10 or > 20000 ||
            question.Alternatives is null || question.Alternatives.Length is < 2 or > 6 ||
            question.CorrectIndex < 0 || question.CorrectIndex >= question.Alternatives.Length ||
            question.Alternatives.Any(a => string.IsNullOrWhiteSpace(a) || a.Trim().Length > 5000) ||
            question.Alternatives.Select(StudyRules.Normalize).Distinct().Count() != question.Alternatives.Length)
            return "invalid_structure";
        return null;
    }
    public static GenerationReviewItem[] Validate(GenerationBatchReview review, IReadOnlyCollection<int> expected)
    {
        if (review.Questions is null || review.Questions.Length != expected.Count || review.Questions.Any(q => q is null) ||
            review.Questions.Select(q => q.Index).Distinct().Count() != expected.Count || review.Questions.Any(q => !expected.Contains(q.Index)))
            throw new AppException(422, "A revisão do bloco não conferiu todas as questões corretamente. Tente novamente; as questões já salvas foram preservadas.");
        return review.Questions.Select(q => q with { ReasonCode = q.Valid ? "approved" : SafeCode(q.ReasonCode) }).ToArray();
    }
}
