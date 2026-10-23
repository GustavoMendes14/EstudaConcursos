using EstudaConcursos.Domain;
namespace EstudaConcursos.Application.Abstractions;

public interface IStudyRepository
{
    Task<bool> ExistsAsync(string userId, Guid sessionId, CancellationToken ct);
    Task<StudySession?> FindAsync(string userId, Guid sessionId, CancellationToken ct);
    Task<StudyItem?> FindItemAsync(Guid sessionId, Guid itemId, bool tracked, CancellationToken ct);
    Task<bool> TryRecordAnswerAsync(Guid sessionId, Guid itemId, Guid choice, bool correct,
        DateTimeOffset answeredAt, CancellationToken ct);
    void Add(StudySession session);
    Task<IReadOnlyList<StudySession>> ListSimulationsAsync(string userId, Guid contestId, CancellationToken ct);
    Task<IReadOnlyList<string>> SimulationSnapshotsAsync(string userId, Guid contestId, CancellationToken ct);
    Task LockSimulationPublicationAsync(string userId, Guid contestId, CancellationToken ct);
    Task<bool> StartSimulationAsync(string userId, Guid id, DateTimeOffset now, CancellationToken ct);
    Task FinishSimulationAsync(string userId, Guid id, DateTimeOffset now, CancellationToken ct);
    Task<bool> RecordSimulationAnswerAsync(string userId, Guid sessionId, Guid itemId, Guid choice, bool correct,
        DateTimeOffset now, DateTimeOffset? deadline, CancellationToken ct);
}
