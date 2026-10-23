namespace EstudaConcursos.Application.Abstractions;

public interface IPdfTextExtractor
{
    Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream content, CancellationToken ct);
}
