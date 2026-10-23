namespace EstudaConcursos.Domain;

public sealed class Question
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public Guid? ContestId { get; set; }
    public string? AnswerSourceUrl { get; set; }
    public string Statement { get; set; } = "";
    public QuestionOrigin Origin
    {
        get; set;
    }
    public string Board { get; set; } = "";
    public string Exam { get; set; } = "";
    public string Role { get; set; } = "";
    public int? Year
    {
        get; set;
    }
    public string? SourceUrl
    {
        get; set;
    }
    public string? SourceReference
    {
        get; set;
    }
    public string Fingerprint { get; set; } = "";
    public Guid CorrectAlternativeId
    {
        get; set;
    }
    public bool Available { get; set; } = true;
    public int Version { get; set; } = 1;
    public string? Model
    {
        get; set;
    }
    public string? Rationale
    {
        get; set;
    }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<Alternative> Alternatives { get; set; } = [];
    public List<QuestionTopic> Topics { get; set; } = [];
}
