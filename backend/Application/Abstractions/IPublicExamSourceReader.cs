namespace EstudaConcursos.Application.Abstractions;

public interface IPublicExamSourceReader
{
    Task<string> Read(string url, IReadOnlyCollection<string> allowedDomains, CancellationToken ct);
    async Task<PublicExamDocument> ReadDocument(string url, IReadOnlyCollection<string> allowedDomains, CancellationToken ct) =>
        new(url, await Read(url, allowedDomains, ct), []);
}
public sealed record PublicExamLink(string Title, string Url);
public sealed record PublicExamDocument(string Url, string Text, IReadOnlyList<PublicExamLink> Links);
