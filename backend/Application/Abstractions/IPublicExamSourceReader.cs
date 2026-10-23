namespace EstudaConcursos.Application.Abstractions;

public interface IPublicExamSourceReader
{
    Task<string> Read(string url, IReadOnlyCollection<string> allowedDomains, CancellationToken ct);
}
