using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class QuestionRepository(StudyDbContext db) : IQuestionRepository
{
    public async Task<IReadOnlyCollection<string>> GenerationStatementKeysAsync(string userId, Guid? contestId, CancellationToken ct) =>
        (await db.Questions.AsNoTracking().Where(q => q.UserId == userId && q.ContestId == contestId)
            .Select(q => q.Statement).ToListAsync(ct)).Select(QuestionNovelty.StatementKey).ToHashSet(StringComparer.Ordinal);
    public async Task<IReadOnlyList<QuestionGenerationReference>> GenerationReferencesAsync(string userId, Guid? contestId, CancellationToken ct) =>
        await db.Questions.AsNoTracking().Where(q => q.UserId == userId && q.ContestId == contestId)
            .OrderByDescending(q => q.CreatedAt).ThenBy(q => q.Id)
            .Select(q => new QuestionGenerationReference(q.Id, q.Statement,
                q.Alternatives.OrderBy(a => a.Position).Select(a => a.Text).ToArray(), q.Topics.Select(t => t.TopicId).ToArray()))
            .ToListAsync(ct);
    public async Task LockGenerationPublicationAsync(string userId, CancellationToken ct)
    {
        // Used only within a short publication transaction; also covers the legacy collection.
        if (await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, u => u.DisplayName), ct) == 0)
            throw new AppException(404, "Usuário não encontrado.");
    }
    public Task<Question?> FindAsync(string userId, Guid id, CancellationToken ct) =>
        db.Questions.SingleOrDefaultAsync(x => x.UserId == userId && x.Id == id, ct);
    public Task<Question?> FindByFingerprintAsync(string userId, string fingerprint, CancellationToken ct, Guid? contestId = null) =>
        db.Questions.Include(x => x.Topics).Include(x => x.Alternatives).FirstOrDefaultAsync(x => x.UserId == userId && x.ContestId == contestId && x.Fingerprint == fingerprint, ct);
    public async Task<PageResponse<QuestionSummary>> ListAsync(string userId, int page, CancellationToken ct, Guid? contestId = null)
    {
        var query = db.Questions.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * 20).Take(20)
            .Select(x => new QuestionSummary(x.Id, x.Statement, x.Origin, x.Board, x.Exam, x.Year,
                x.SourceUrl, x.Available, x.Topics.Select(t => t.TopicId).ToArray(), x.ContestId)).ToListAsync(ct);
        return new(items, total, page);
    }
    public async Task<IReadOnlyList<Question>> SelectRandomAsync(string userId, IReadOnlyCollection<Guid> topicIds,
        QuestionOrigin? origin, int count, CancellationToken ct, Guid? contestId = null)
    {
        var query = EligibleQuery(userId, topicIds, origin, contestId);
        return await query.OrderBy(x => EF.Functions.Random()).Take(count).Include(x => x.Alternatives)
            .Include(x => x.Topics).AsSingleQuery().ToListAsync(ct);
    }
    public async Task<IReadOnlyList<Guid>> ListEligibleIdsAsync(string userId, IReadOnlyCollection<Guid> topicIds,
        QuestionOrigin? origin, CancellationToken ct, Guid? contestId = null) =>
        await EligibleQuery(userId, topicIds, origin, contestId).Select(x => x.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<QuestionAttemptRow>> ListTrainingAttemptsAsync(string userId,
        IReadOnlyCollection<Guid> questionIds, CancellationToken ct, Guid? contestId = null)
    {
        if (questionIds.Count == 0) return [];
        return await (from item in db.StudyItems.AsNoTracking()
                      join session in db.Sessions.AsNoTracking() on item.StudySessionId equals session.Id
                      where session.UserId == userId && session.ContestId == contestId && session.SimulationPlan == null
                            && item.AnsweredAt != null && item.IsCorrect != null && questionIds.Contains(item.QuestionId)
                      select new QuestionAttemptRow(item.QuestionId, item.IsCorrect!.Value, item.AnsweredAt!.Value, item.Id))
            .ToListAsync(ct);
    }
    public async Task<IReadOnlyList<Question>> LoadByIdsAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        return await db.Questions.AsNoTracking().Where(x => x.UserId == userId && x.Available && ids.Contains(x.Id))
            .Include(x => x.Alternatives).Include(x => x.Topics).AsSingleQuery().ToListAsync(ct);
    }
    private IQueryable<Question> EligibleQuery(string userId, IReadOnlyCollection<Guid> topicIds,
        QuestionOrigin? origin, Guid? contestId)
    {
        var query = db.Questions.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId && x.Available);
        if (origin.HasValue)
            query = query.Where(x => x.Origin == origin);
        if (topicIds.Count > 0)
            query = query.Where(x => x.Topics.Any(t => topicIds.Contains(t.TopicId)));
        return query;
    }
    public void Add(Question question) => db.Questions.Add(question);
    public void AddReport(QuestionReport report) => db.Reports.Add(report);
}
