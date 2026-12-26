using System.Net;
using System.Net.Http.Headers;
using System.Text;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Infrastructure;
using Xunit;
namespace EstudaConcursos.Tests;

public sealed class PublicExamDocumentTests
{
    [Theory]
    [InlineData(401, "access_denied")]
    [InlineData(403, "access_denied")]
    [InlineData(404, "http_error")]
    [InlineData(503, "http_error")]
    public async Task SourceHttpFailuresKeepStatusWithoutExposingTheResponseBody(int status, string code)
    {
        using var handler = new HtmlHandler("PRIVATE_ERROR_PAGE") { Status = (HttpStatusCode)status };
        using var client = new HttpClient(handler);
        var reader = new PublicExamSourceReader(new Factory(client), new EmptyPdf());
        var error = await Assert.ThrowsAsync<ExamSourceAccessException>(() =>
            reader.ReadDocument("https://example.org/proof.pdf", ["example.org"], default));
        Assert.Equal(status, error.HttpStatus); Assert.Equal(code, error.Code);
        Assert.Null(error.ProviderError); Assert.DoesNotContain("PRIVATE_ERROR_PAGE", error.Message);
    }
    [Fact]
    public async Task HtmlReaderKeepsSafeObservedDocumentLinksAndRemovesExecutableMarkup()
    {
        using var handler = new HtmlHandler("""
            <script><a href="https://example.org/fake.pdf">ignore</a></script>
            <a href="/proof.pdf">Prova &amp; alternativas</a>
            <a href='answers.pdf'><b>Gabarito definitivo</b></a>
            <a href="https://outside.test/a.pdf">Outra fonte</a>
            <a href="http://example.org/insecure">Insegura</a>
            <a href="https://user:password@example.org/a">Credencial</a>
            <a href="javascript:alert(1)">Script</a>
            <a href="/proof.pdf">Repetida</a>
            """);
        using var client = new HttpClient(handler);
        var reader = new PublicExamSourceReader(new Factory(client), new EmptyPdf());
        var document = await reader.ReadDocument("https://example.org/contest", ["example.org"], default);
        Assert.Equal(2, document.Links.Count);
        Assert.Equal("https://example.org/proof.pdf", document.Links[0].Url);
        Assert.Equal("https://example.org/answers.pdf", document.Links[1].Url);
        Assert.Equal("Prova & alternativas", document.Links[0].Title);
        Assert.DoesNotContain("ignore", document.Text); Assert.DoesNotContain("<b>", document.Text);
    }
    [Fact]
    public async Task RedirectCannotEscapeTheAllowedSourceDomains()
    {
        using var handler = new HtmlHandler("") { Redirect = "https://evil.test/private" };
        using var client = new HttpClient(handler);
        var reader = new PublicExamSourceReader(new Factory(client), new EmptyPdf());
        await Assert.ThrowsAsync<AppException>(() => reader.ReadDocument("https://example.org/page", ["example.org"], default));
        Assert.Equal(1, handler.Calls);
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory { public HttpClient CreateClient(string name) => client; }
    private sealed class EmptyPdf : IPdfTextExtractor
    { public Task<IReadOnlyList<PdfPageText>> ExtractAsync(Stream stream, CancellationToken ct) => throw new NotSupportedException(); }
    private sealed class HtmlHandler(string html) : HttpMessageHandler
    {
        public string? Redirect { get; set; }
        public int Calls { get; private set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var response = new HttpResponseMessage(Redirect is null ? Status : HttpStatusCode.Redirect);
            response.Content = new StringContent(html, Encoding.UTF8, "text/html");
            if (Redirect is not null) response.Headers.Location = new Uri(Redirect);
            return Task.FromResult(response);
        }
    }
}
