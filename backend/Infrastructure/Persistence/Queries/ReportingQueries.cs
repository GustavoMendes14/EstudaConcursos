using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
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
    public async Task<ReportingDataset> GetReportingDatasetAsync(string userId, CancellationToken ct, Guid? contestId = null)
    {
        var topics = await db.Topics.AsNoTracking()
            .Where(x => x.UserId == userId && x.ContestId == contestId)
            .Select(x => new ReportingTopicInfo(x.Id, x.Name, x.ParentId))
            .ToListAsync(ct);

        var availableQuestions = await db.Questions.AsNoTracking()
            .Where(x => x.UserId == userId && x.ContestId == contestId && x.Available)
            .Select(x => new ReportingAvailableQuestion(x.Id, x.Origin, x.Topics.Select(t => t.TopicId).ToArray()))
            .ToListAsync(ct);

        var rawAttempts = await (from item in db.StudyItems.AsNoTracking()
                                 join session in db.Sessions.AsNoTracking() on item.StudySessionId equals session.Id
                                 where session.UserId == userId && session.ContestId == contestId
                                       && session.SimulationPlan == null && item.AnsweredAt != null && item.IsCorrect != null
                                 select new { item.Id, item.QuestionId, IsCorrect = item.IsCorrect!.Value, AnsweredAt = item.AnsweredAt!.Value, item.Snapshot })
            .ToListAsync(ct);

        var attempts = new List<ReportingAttemptSnapshot>(rawAttempts.Count);
        foreach (var row in rawAttempts)
        {
            var snapshot = QuestionSnapshot.Parse(row.Snapshot);
            IReadOnlyList<Guid> topicIds = snapshot.TopicIds is { Count: > 0 } list ? list : [];
            attempts.Add(new(row.Id, row.QuestionId, row.IsCorrect, row.AnsweredAt, snapshot.Origin, topicIds));
        }

        return new(topics, availableQuestions, attempts);
    }
}
