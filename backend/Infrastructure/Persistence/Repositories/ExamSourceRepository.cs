using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class ExamSourceRepository(StudyDbContext db) : IExamSourceRepository
{
    public async Task<IReadOnlyList<ExamSourceResponse>> ListAsync(string userId, Guid contestId, CancellationToken ct) =>
        await db.ExamSources.AsNoTracking().Where(x => x.UserId == userId && x.ContestId == contestId).OrderByDescending(x => x.CreatedAt)
            .Take(1000).Select(x => new ExamSourceResponse(x.Id, x.ContestId, x.TopicId,
                db.Topics.Where(t => t.Id == x.TopicId).Select(t => t.Name).First(), x.Title, x.Url, x.AnswerUrl, x.Note)).ToListAsync(ct);
    public Task<ExamSource?> FindAsync(string userId, Guid topicId, string url, CancellationToken ct) =>
        db.ExamSources.SingleOrDefaultAsync(x => x.UserId == userId && x.TopicId == topicId && x.Url == url, ct);
    public void Add(ExamSource source) => db.ExamSources.Add(source);
}
