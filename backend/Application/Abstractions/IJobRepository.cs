using EstudaConcursos.Domain;
namespace EstudaConcursos.Application.Abstractions;

public interface IJobRepository
{
    Task<int> CountActiveAsync(string userId, CancellationToken ct);
    Task<IReadOnlyList<BackgroundJob>> ListAsync(string userId, CancellationToken ct);
    Task<IReadOnlyList<BackgroundJob>> TopicGuidesAsync(string userId, Guid? contestId, CancellationToken ct);
    Task<BackgroundJob?> FindAsync(string userId, Guid id, CancellationToken ct);
    Task<BackgroundJob?> FindNoticeAnalysisAsync(string userId, string payload, CancellationToken ct);
    Task<IReadOnlyList<BackgroundJob>> ChildrenAsync(string userId, Guid parentId, CancellationToken ct);
    Task<IReadOnlyList<BackgroundJob>> ChildrenForUpdateAsync(string userId, Guid parentId, CancellationToken ct);
    Task<BackgroundJob?> FindBatchAsync(string userId, Guid contestId, JobKind kind, CancellationToken ct, bool includeCompleted = false);
    Task<BackgroundJob?> LatestSimulationBatchAsync(string userId, Guid contestId, CancellationToken ct);
    void Add(BackgroundJob job);
}
