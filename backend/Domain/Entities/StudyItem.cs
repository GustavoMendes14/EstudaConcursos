namespace EstudaConcursos.Domain;

public sealed class StudyItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StudySessionId
    {
        get; set;
    }
    public Guid QuestionId
    {
        get; set;
    }
    public int Position
    {
        get; set;
    }
    public string Snapshot { get; set; } = "";
    public Guid? SelectedAlternativeId
    {
        get; set;
    }
    public bool? IsCorrect
    {
        get; set;
    }
    public DateTimeOffset? AnsweredAt
    {
        get; set;
    }
    public string? Explanation
    {
        get; set;
    }
}
