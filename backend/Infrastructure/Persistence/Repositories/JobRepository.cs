using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class JobRepository(StudyDbContext db) : IJobRepository
{
    public Task<int> CountActiveAsync(string userId, CancellationToken ct) =>
        db.Jobs.CountAsync(x => x.UserId == userId && x.ParentJobId == null && x.Kind != JobKind.GenerateSimulation && x.Kind != JobKind.PrepareSimulation &&
            (x.Status == JobStatus.Queued || x.Status == JobStatus.Processing), ct);
    public async Task<IReadOnlyList<BackgroundJob>> TopicGuidesAsync(string userId, Guid? contestId, CancellationToken ct) =>
        await db.Jobs.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId && x.Kind == JobKind.GenerateTopicGuide)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<BackgroundJob>> ListAsync(string userId, CancellationToken ct)
    {
        var recent = await db.Jobs.AsNoTracking().Where(x => x.UserId == userId && x.ParentJobId == null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Select(x => x.Id).Take(20).ToArrayAsync(ct);
        return await db.Jobs.AsNoTracking().Where(x => x.UserId == userId && x.ParentJobId == null &&
            (x.Status != JobStatus.Completed || recent.Contains(x.Id))).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(ct);
    }
    public Task<BackgroundJob?> FindAsync(string userId, Guid id, CancellationToken ct) =>
        db.Jobs.SingleOrDefaultAsync(x => x.UserId == userId && x.Id == id, ct);
    public Task<BackgroundJob?> FindNoticeAnalysisAsync(string userId, string payload, CancellationToken ct) =>
        db.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && x.Kind == JobKind.AnalyzeNotice &&
            x.Payload == payload && (x.Status == JobStatus.Queued || x.Status == JobStatus.Processing || x.Status == JobStatus.Completed), ct);
    public void Add(BackgroundJob job) => db.Jobs.Add(job);
    public Task<BackgroundJob?> LatestSimulationBatchAsync(string userId, Guid contestId, CancellationToken ct) =>
        db.Jobs.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId && x.Kind == JobKind.GenerateSimulation && x.ParentJobId == null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
    public async Task<IReadOnlyList<BackgroundJob>> ChildrenAsync(string userId, Guid parentId, CancellationToken ct) =>
        await db.Jobs.AsNoTracking().Where(x => x.UserId == userId && x.ParentJobId == parentId).OrderBy(x => x.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<BackgroundJob>> ChildrenForUpdateAsync(string userId, Guid parentId, CancellationToken ct) =>
        await db.Jobs.Where(x => x.UserId == userId && x.ParentJobId == parentId).OrderBy(x => x.Id).ToListAsync(ct);
    public Task<BackgroundJob?> FindBatchAsync(string userId, Guid contestId, JobKind kind, CancellationToken ct, bool includeCompleted = false) =>
        db.Jobs.FirstOrDefaultAsync(x => x.UserId == userId && x.ContestId == contestId && x.ParentJobId == null && x.Kind == kind &&
            (includeCompleted || x.Status == JobStatus.Queued || x.Status == JobStatus.Processing ||
                kind == JobKind.ResearchContest && x.Status == JobStatus.Paused), ct);
}
