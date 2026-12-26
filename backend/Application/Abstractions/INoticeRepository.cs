using EstudaConcursos.Domain;
namespace EstudaConcursos.Application.Abstractions;

public interface INoticeRepository
{
    Task<ExamNotice?> FindAsync(string userId, Guid id, CancellationToken ct);
    Task<ExamNotice?> FindDuplicateAsync(string userId, string hash, string role, CancellationToken ct);
    Task<IReadOnlyList<NoticeResponse>> ListAsync(string userId, CancellationToken ct);
    Task<IReadOnlyList<ExamNotice>> CalendarAsync(string userId, CancellationToken ct);
    void Add(ExamNotice notice);
}
