namespace EstudaConcursos.Domain;

public sealed class StudySession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public Guid? ContestId { get; set; }
    public string? SimulationPlan { get; set; }
    public Guid? GenerationJobId { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<StudyItem> Items { get; set; } = [];
}
