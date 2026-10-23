using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class ReportingQueries(StudyDbContext db) : IReportingQueries
{
    public async Task<StudyTotals> GetTotalsAsync(string userId, CancellationToken ct, Guid? contestId = null)
    {
        var answered = from item in db.StudyItems.AsNoTracking()
                       join session in db.Sessions on item.StudySessionId equals session.Id
                       where session.UserId == userId && session.ContestId == contestId && session.SimulationPlan == null && item.AnsweredAt != null
                       select item;
        var total = await answered.CountAsync(ct);
        var correct = await answered.CountAsync(x => x.IsCorrect == true, ct);
        var recent = await db.Sessions.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId && x.SimulationPlan == null)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(5)
            .Select(x => new SessionSummary(x.Id, x.CreatedAt, x.Items.Count,
                x.Items.Count(i => i.AnsweredAt != null), x.Items.Count(i => i.IsCorrect == true))).ToListAsync(ct);
        return new(await db.Topics.CountAsync(x => x.UserId == userId && x.ContestId == contestId, ct),
            await db.Questions.CountAsync(x => x.UserId == userId && x.ContestId == contestId && x.Available, ct), total, correct, recent);
    }
    public async Task<PageResponse<SessionSummary>> GetHistoryAsync(string userId, int page, CancellationToken ct, Guid? contestId = null)
    {
        var query = db.Sessions.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId && x.SimulationPlan == null);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * 20).Take(20).Select(x => new SessionSummary(x.Id, x.CreatedAt,
                x.Items.Count, x.Items.Count(i => i.AnsweredAt != null), x.Items.Count(i => i.IsCorrect == true))).ToListAsync(ct);
        return new(items, total, page);
    }
}
