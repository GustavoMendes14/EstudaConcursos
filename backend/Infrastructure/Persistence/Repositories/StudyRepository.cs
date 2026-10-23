using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class StudyRepository(StudyDbContext db) : IStudyRepository
{
    public Task<bool> ExistsAsync(string userId, Guid sessionId, CancellationToken ct) =>
        db.Sessions.AnyAsync(x => x.Id == sessionId && x.UserId == userId, ct);
    public Task<StudySession?> FindAsync(string userId, Guid sessionId, CancellationToken ct) =>
        db.Sessions.AsNoTracking().Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == sessionId && x.UserId == userId, ct);
    public Task<StudyItem?> FindItemAsync(Guid sessionId, Guid itemId, bool tracked, CancellationToken ct)
    {
        var query = tracked ? db.StudyItems : db.StudyItems.AsNoTracking();
        return query.SingleOrDefaultAsync(x => x.Id == itemId && x.StudySessionId == sessionId, ct);
    }
    public async Task<bool> TryRecordAnswerAsync(Guid sessionId, Guid itemId, Guid choice, bool correct,
        DateTimeOffset answeredAt, CancellationToken ct) =>
        await db.StudyItems.Where(x => x.StudySessionId == sessionId && x.Id == itemId && x.SelectedAlternativeId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SelectedAlternativeId, choice)
                .SetProperty(x => x.IsCorrect, correct).SetProperty(x => x.AnsweredAt, answeredAt), ct) > 0;
    public void Add(StudySession session) => db.Sessions.Add(session);
    public async Task<IReadOnlyList<StudySession>> ListSimulationsAsync(string userId, Guid contestId, CancellationToken ct) =>
        await db.Sessions.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId && x.SimulationPlan != null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<string>> SimulationSnapshotsAsync(string userId, Guid contestId, CancellationToken ct) =>
        await (from item in db.StudyItems.AsNoTracking() join session in db.Sessions.AsNoTracking() on item.StudySessionId equals session.Id
               where session.UserId == userId && session.ContestId == contestId && session.SimulationPlan != null
               orderby session.CreatedAt descending, item.Position
               select item.Snapshot).ToListAsync(ct);
    public async Task LockSimulationPublicationAsync(string userId, Guid contestId, CancellationToken ct) =>
        // Called inside the batch completion transaction. Serializes publication for this owner's contest.
        await db.Notices.Where(x => x.Id == contestId && x.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Board, x => x.Board), ct);
    public async Task<bool> StartSimulationAsync(string userId, Guid id, DateTimeOffset now, CancellationToken ct) =>
        await db.Sessions.Where(x => x.UserId == userId && x.Id == id && x.SimulationPlan != null && x.StartedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.StartedAt, now), ct) > 0;
    public async Task FinishSimulationAsync(string userId, Guid id, DateTimeOffset now, CancellationToken ct) =>
        await db.Sessions.Where(x => x.UserId == userId && x.Id == id && x.StartedAt != null && x.FinishedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.FinishedAt, now), ct);
    public async Task<bool> RecordSimulationAnswerAsync(string userId, Guid sessionId, Guid itemId, Guid choice, bool correct,
        DateTimeOffset now, DateTimeOffset? deadline, CancellationToken ct)
    {
        if (deadline.HasValue && now >= deadline.Value) return false;
        // Serialize submission and finalization on the session row, including across API instances.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var open = await db.Sessions.Where(x => x.Id == sessionId && x.UserId == userId && x.SimulationPlan != null &&
            x.StartedAt != null && x.FinishedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.StartedAt, x => x.StartedAt), ct);
        if (open == 0) return false;
        var saved = await TryRecordAnswerAsync(sessionId, itemId, choice, correct, now, ct);
        await transaction.CommitAsync(ct);
        return saved;
    }
}
