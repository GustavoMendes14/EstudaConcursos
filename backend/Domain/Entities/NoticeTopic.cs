namespace EstudaConcursos.Domain;

public sealed class NoticeTopic
{
    public Guid ExamNoticeId
    {
        get; set;
    }
    public Guid TopicId
    {
        get; set;
    }
    public int Page
    {
        get; set;
    }
    public string Evidence { get; set; } = "";
}
