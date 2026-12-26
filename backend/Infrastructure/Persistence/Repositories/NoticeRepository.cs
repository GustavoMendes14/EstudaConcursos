using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class NoticeRepository(StudyDbContext db) : INoticeRepository
{
    public async Task<IReadOnlyList<ExamNotice>> CalendarAsync(string userId, CancellationToken ct) =>
        await db.Notices.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
    public Task<ExamNotice?> FindAsync(string userId, Guid id, CancellationToken ct) =>
        db.Notices.Include(x => x.Topics).SingleOrDefaultAsync(x => x.UserId == userId && x.Id == id, ct);
    public Task<ExamNotice?> FindDuplicateAsync(string userId, string hash, string role, CancellationToken ct) =>
        db.Notices.FirstOrDefaultAsync(x => x.UserId == userId && x.Sha256 == hash && x.Role == role, ct);
    public async Task<IReadOnlyList<NoticeResponse>> ListAsync(string userId, CancellationToken ct) =>
        await db.Notices.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id).Select(x => new NoticeResponse(x.Id, x.Title, x.FileName, x.Board,
                x.Role, x.CreatedAt, x.Topics.Select(t => new NoticeTopicResponse(t.TopicId, t.Page, t.Evidence,
                    db.Topics.Where(topic => topic.Id == t.TopicId).Select(topic => topic.Name).First())).ToList(), x.SourceDomains, x.ResearchAfterAnalysis)).ToListAsync(ct);
    public void Add(ExamNotice notice) => db.Notices.Add(notice);
}
