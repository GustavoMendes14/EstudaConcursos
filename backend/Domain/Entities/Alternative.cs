namespace EstudaConcursos.Domain;

public sealed class Alternative
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuestionId
    {
        get; set;
    }
    public int Position
    {
        get; set;
    }
    public string Text { get; set; } = "";
}
