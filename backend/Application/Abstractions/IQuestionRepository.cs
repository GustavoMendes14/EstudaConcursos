using EstudaConcursos.Domain;
namespace EstudaConcursos.Application.Abstractions;

public interface IQuestionRepository
{
    Task<Question?> FindAsync(string userId, Guid id, CancellationToken ct);
    Task<Question?> FindByFingerprintAsync(string userId, string fingerprint, CancellationToken ct, Guid? contestId = null);
    Task<PageResponse<QuestionSummary>> ListAsync(string userId, int page, CancellationToken ct, Guid? contestId = null);
    Task<IReadOnlyList<Question>> SelectRandomAsync(string userId, IReadOnlyCollection<Guid> topicIds,
        QuestionOrigin? origin, int count, CancellationToken ct, Guid? contestId = null);
    void Add(Question question);
    void AddReport(QuestionReport report);
}
