using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
namespace EstudaConcursos.Infrastructure;

public sealed class PdfPigTextExtractor : IPdfTextExtractor
{
    public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream content, CancellationToken ct)
    {
        using var document = PdfDocument.Open(content);
        if (document.NumberOfPages > 250)
            throw new AppException(400, "O PDF ultrapassa o limite inicial de 250 páginas.");
        var result = new List<PdfPageText>();
        var length = 0;
        foreach (var page in document.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            var text = ContentOrderTextExtractor.GetText(page);
            length += text.Length;
            if (length > 200000)
                throw new AppException(400, "O edital excede o limite inicial de texto. Envie o anexo de conteúdo programático.");
            result.Add(new(page.Number, text));
        }
        return Task.FromResult<IReadOnlyList<PdfPageText>>(result);
    }
}
