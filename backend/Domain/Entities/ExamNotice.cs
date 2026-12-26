namespace EstudaConcursos.Domain;

public sealed class ExamNotice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public string FileName { get; set; } = "";
    public string StorageName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Role { get; set; } = "";
    public string Board { get; set; } = "";
    public string SourceDomains { get; set; } = "";
    public bool ResearchAfterAnalysis { get; set; } = true;
    public string Title { get; set; } = "";
    public string CalendarJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<NoticeTopic> Topics { get; set; } = [];
}
