using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class TopicRepository(StudyDbContext db) : ITopicRepository
{
    public async Task<IReadOnlyList<Topic>> ListAsync(string userId, CancellationToken ct, Guid? contestId = null) =>
        await db.Topics.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId).OrderBy(x => x.Name).ToListAsync(ct);
    public async Task<IReadOnlyList<TopicResponse>> ListWithCountsAsync(string userId, CancellationToken ct, Guid? contestId = null) =>
        await db.Topics.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId).OrderBy(x => x.Name)
            .Select(x => new TopicResponse(x.Id, x.Name, x.ParentId, db.Questions.Count(q => q.UserId == userId &&
                q.Available && q.Topics.Any(t => t.TopicId == x.Id)), x.ContestId)).ToListAsync(ct);
    public Task<Topic?> FindAsync(string userId, Guid id, CancellationToken ct) =>
        db.Topics.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
    public Task<Topic?> FindByNameAsync(string userId, Guid? parentId, string normalizedName, CancellationToken ct, Guid? contestId = null) =>
        db.Topics.SingleOrDefaultAsync(x => x.UserId == userId && x.ContestId == contestId && x.ParentId == parentId && x.NormalizedName == normalizedName, ct);
    public Task<int> CountOwnedAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        db.Topics.CountAsync(x => x.UserId == userId && ids.Contains(x.Id), ct);
    public void Add(Topic topic) => db.Topics.Add(topic);
}
