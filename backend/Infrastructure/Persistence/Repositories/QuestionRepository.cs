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
    public Task<Question?> FindDetailedAsync(string userId, Guid id, CancellationToken ct) =>
        db.Questions.Include(x => x.Alternatives).Include(x => x.Topics).AsSingleQuery()
            .SingleOrDefaultAsync(x => x.UserId == userId && x.Id == id, ct);
    public async Task<IReadOnlyList<QuestionReport>> ListReportsAsync(string userId, Guid questionId, CancellationToken ct) =>
        await db.Reports.AsNoTracking()
            .Where(x => x.UserId == userId && x.QuestionId == questionId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .ToListAsync(ct);
    public Task<Question?> FindByFingerprintAsync(string userId, string fingerprint, CancellationToken ct, Guid? contestId = null) =>
        db.Questions.Include(x => x.Topics).Include(x => x.Alternatives).FirstOrDefaultAsync(x => x.UserId == userId && x.ContestId == contestId && x.Fingerprint == fingerprint, ct);
    public async Task<PageResponse<QuestionSummary>> ListAsync(string userId, int page, CancellationToken ct, Guid? contestId = null,
        IReadOnlyCollection<Guid>? topicIds = null, QuestionOrigin? origin = null, bool? available = null,
        string? query = null, string? board = null)
    {
        var baseQuery = db.Questions.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId);
        if (origin.HasValue)
            baseQuery = baseQuery.Where(x => x.Origin == origin.Value);
        if (available.HasValue)
            baseQuery = baseQuery.Where(x => x.Available == available.Value);
        if (topicIds is { Count: > 0 })
            baseQuery = baseQuery.Where(x => x.Topics.Any(t => topicIds.Contains(t.TopicId)));

        var hasQuery = !string.IsNullOrWhiteSpace(query);
        var hasBoard = !string.IsNullOrWhiteSpace(board);
        if (!hasQuery && !hasBoard)
        {
            var total = await baseQuery.CountAsync(ct);
            var items = await ProjectSummaries(
                baseQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Skip((page - 1) * 20).Take(20), ct);
            return new(items, total, page);
        }

        var normalizedQuery = hasQuery ? StudyRules.Normalize(query!) : "";
        var normalizedBoard = hasBoard ? StudyRules.Normalize(board!) : "";
        var candidates = await baseQuery
            .Select(x => new { x.Id, x.Origin, x.Statement, x.Board, x.Exam, x.SourceReference, x.CreatedAt })
            .ToListAsync(ct);

        var matchedIds = candidates
            .Where(x =>
            {
                if (hasBoard && !StudyRules.Normalize(x.Board).Contains(normalizedBoard, StringComparison.Ordinal))
                    return false;
                if (!hasQuery) return true;
                if (StudyRules.Normalize(x.Statement).Contains(normalizedQuery, StringComparison.Ordinal)) return true;
                if (StudyRules.Normalize(x.Exam).Contains(normalizedQuery, StringComparison.Ordinal)) return true;
                if (StudyRules.Normalize(x.Board).Contains(normalizedQuery, StringComparison.Ordinal)) return true;
                return x.Origin == QuestionOrigin.PreviousExam
                    && !string.IsNullOrWhiteSpace(x.SourceReference)
                    && StudyRules.Normalize(x.SourceReference).Contains(normalizedQuery, StringComparison.Ordinal);
            })
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Select(x => x.Id)
            .ToArray();

        var pageIds = matchedIds.Skip((page - 1) * 20).Take(20).ToArray();
        if (pageIds.Length == 0)
            return new([], matchedIds.Length, page);

        var loaded = (await ProjectSummaries(db.Questions.AsNoTracking().Where(x => x.UserId == userId && pageIds.Contains(x.Id)), ct))
            .ToDictionary(x => x.Id);
        var ordered = pageIds.Where(loaded.ContainsKey).Select(id => loaded[id]).ToArray();
        return new(ordered, matchedIds.Length, page);
    }
    public async Task<QuestionBankSummaryResponse> GetSummaryAsync(string userId, CancellationToken ct, Guid? contestId = null)
    {
        var rows = await db.Questions.AsNoTracking()
            .Where(x => x.UserId == userId && x.ContestId == contestId)
            .Select(x => new { x.Available, x.Origin, x.Board })
            .ToListAsync(ct);
        var total = rows.Count;
        var available = rows.Count(x => x.Available);
        var previous = rows.Count(x => x.Origin == QuestionOrigin.PreviousExam);
        var ai = rows.Count(x => x.Origin == QuestionOrigin.AiGenerated);
        var boards = rows.Select(x => x.Board.Trim())
            .Where(b => b.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new(total, available, total - available, previous, ai, boards);
    }
    private Task<List<QuestionSummary>> ProjectSummaries(IQueryable<Question> query, CancellationToken ct) =>
        query.Select(x => new QuestionSummary(
            x.Id, x.Statement, x.Origin, x.Board, x.Exam, x.Year, x.SourceUrl, x.Available,
            x.Topics.Select(t => t.TopicId).ToArray(), x.ContestId, x.Version,
            db.Reports.Count(r => r.QuestionId == x.Id)))
        .ToListAsync(ct);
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
    public void Remove(Question question) => db.Questions.Remove(question);
    public void AddAlternative(Alternative alternative) => db.Set<Alternative>().Add(alternative);
    public void RemoveAlternative(Alternative alternative) => db.Set<Alternative>().Remove(alternative);
    public void AddReport(QuestionReport report) => db.Reports.Add(report);
}
