namespace EstudaConcursos.Domain;

public sealed class BackgroundJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public Guid? ContestId { get; set; }
    public Guid? ParentJobId { get; set; }
    public string? Label { get; set; }
    public JobKind Kind
    {
        get; set;
    }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public string Payload { get; set; } = "{}";
    public string? Result
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }
    public int Attempts
    {
        get; set;
    }
    public Guid? LeaseId { get; set; }
    public string? Checkpoint { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
