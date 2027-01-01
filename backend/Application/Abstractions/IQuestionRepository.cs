using EstudaConcursos.Domain;
namespace EstudaConcursos.Application.Abstractions;

public interface IQuestionRepository
{
    Task<IReadOnlyList<QuestionGenerationReference>> GenerationReferencesAsync(string userId, Guid? contestId, CancellationToken ct);
    Task<IReadOnlyCollection<string>> GenerationStatementKeysAsync(string userId, Guid? contestId, CancellationToken ct);
    Task LockGenerationPublicationAsync(string userId, CancellationToken ct);
    Task<Question?> FindAsync(string userId, Guid id, CancellationToken ct);
    Task<Question?> FindDetailedAsync(string userId, Guid id, CancellationToken ct);
    Task<IReadOnlyList<QuestionReport>> ListReportsAsync(string userId, Guid questionId, CancellationToken ct);
    Task<Question?> FindByFingerprintAsync(string userId, string fingerprint, CancellationToken ct, Guid? contestId = null);
    Task<PageResponse<QuestionSummary>> ListAsync(string userId, int page, CancellationToken ct, Guid? contestId = null,
        IReadOnlyCollection<Guid>? topicIds = null, QuestionOrigin? origin = null, bool? available = null,
        string? query = null, string? board = null);
    Task<QuestionBankSummaryResponse> GetSummaryAsync(string userId, CancellationToken ct, Guid? contestId = null);
    Task<IReadOnlyList<Question>> SelectRandomAsync(string userId, IReadOnlyCollection<Guid> topicIds,
        QuestionOrigin? origin, int count, CancellationToken ct, Guid? contestId = null);
    Task<IReadOnlyList<Guid>> ListEligibleIdsAsync(string userId, IReadOnlyCollection<Guid> topicIds,
        QuestionOrigin? origin, CancellationToken ct, Guid? contestId = null);
    Task<IReadOnlyList<QuestionAttemptRow>> ListTrainingAttemptsAsync(string userId,
        IReadOnlyCollection<Guid> questionIds, CancellationToken ct, Guid? contestId = null);
    Task<IReadOnlyList<Question>> LoadByIdsAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    void Add(Question question);
    void Remove(Question question);
    void AddAlternative(Alternative alternative);
    void RemoveAlternative(Alternative alternative);
    void AddReport(QuestionReport report);
}
