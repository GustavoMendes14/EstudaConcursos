using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class QuestionRepository(StudyDbContext db) : IQuestionRepository
{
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
        var query = db.Questions.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId && x.Available);
        if (origin.HasValue)
            query = query.Where(x => x.Origin == origin);
        if (topicIds.Count > 0)
            query = query.Where(x => x.Topics.Any(t => topicIds.Contains(t.TopicId)));
        return await query.OrderBy(x => EF.Functions.Random()).Take(count).Include(x => x.Alternatives)
            .Include(x => x.Topics).AsSingleQuery().ToListAsync(ct);
    }
    public void Add(Question question) => db.Questions.Add(question);
    public void AddReport(QuestionReport report) => db.Reports.Add(report);
}
