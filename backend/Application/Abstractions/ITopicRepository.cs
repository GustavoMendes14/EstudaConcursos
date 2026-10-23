using EstudaConcursos.Domain;
namespace EstudaConcursos.Application.Abstractions;

public interface ITopicRepository
{
    Task<IReadOnlyList<Topic>> ListAsync(string userId, CancellationToken ct, Guid? contestId = null);
    Task<IReadOnlyList<TopicResponse>> ListWithCountsAsync(string userId, CancellationToken ct, Guid? contestId = null);
    Task<Topic?> FindAsync(string userId, Guid id, CancellationToken ct);
    Task<Topic?> FindByNameAsync(string userId, Guid? parentId, string normalizedName, CancellationToken ct, Guid? contestId = null);
    Task<int> CountOwnedAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    void Add(Topic topic);
}
