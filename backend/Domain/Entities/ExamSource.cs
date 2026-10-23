namespace EstudaConcursos.Domain;

public sealed class ExamSource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public Guid ContestId { get; set; }
    public Guid TopicId { get; set; }
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string? AnswerUrl { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
