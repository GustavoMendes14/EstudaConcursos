using EstudaConcursos.Domain;
namespace EstudaConcursos.Application.Abstractions;

public interface IExamSourceRepository
{
    Task<IReadOnlyList<ExamSourceResponse>> ListAsync(string userId, Guid contestId, CancellationToken ct);
    Task<ExamSource?> FindAsync(string userId, Guid topicId, string url, CancellationToken ct);
    void Add(ExamSource source);
}
public sealed record ExamSourceResponse(Guid Id, Guid ContestId, Guid TopicId, string TopicName, string Title,
    string Url, string? AnswerUrl, string Note);
