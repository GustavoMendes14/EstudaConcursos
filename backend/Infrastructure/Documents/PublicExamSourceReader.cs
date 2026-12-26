using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
namespace EstudaConcursos.Infrastructure;

public sealed partial class PublicExamSourceReader(IHttpClientFactory clients, IPdfTextExtractor pdf) : IPublicExamSourceReader
{
    public async Task<string> Read(string url, IReadOnlyCollection<string> allowedDomains, CancellationToken ct) =>
        (await ReadDocument(url, allowedDomains, ct)).Text;
    public async Task<PublicExamDocument> ReadDocument(string url, IReadOnlyCollection<string> allowedDomains, CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient("ExamSources");
            for (var redirect = 0; redirect < 4; redirect++)
            {
                if (!SourceDomainRules.Allows(url, allowedDomains)) throw new AppException(422, "A fonte está fora dos domínios permitidos.");
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                { url = new Uri(new Uri(url), location).AbsoluteUri; continue; }
                if (!response.IsSuccessStatusCode)
                    throw new ExamSourceAccessException(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
                        ? "access_denied" : "http_error", (int)response.StatusCode,
                        $"A fonte pública recusou o acesso (HTTP {(int)response.StatusCode}); não foi possível conferir a prova e o gabarito.");
                if (response.Content.Headers.ContentLength > 8 * 1024 * 1024) throw new AppException(422, "Fonte acima do limite de oito MB.");
                await using var body = await response.Content.ReadAsStreamAsync(ct);
                using var memory = new MemoryStream(); var buffer = new byte[32768]; int read;
                while ((read = await body.ReadAsync(buffer, ct)) > 0)
                {
                    if (memory.Length + read > 8 * 1024 * 1024) throw new AppException(422, "Fonte acima do limite de oito MB.");
                    memory.Write(buffer, 0, read);
                }
                var bytes = memory.ToArray();
                if (bytes.AsSpan().StartsWith("%PDF-"u8))
                    return new(url, string.Join("\n", (await pdf.ExtractAsync(new MemoryStream(bytes), ct)).Select(p => p.Text)), []);
                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (mediaType is not ("text/html" or "text/plain")) throw new AppException(422, "Formato da fonte não suportado para conferência.");
                var html = System.Text.Encoding.UTF8.GetString(bytes);
                var text = WebUtility.HtmlDecode(Tags().Replace(Scripts().Replace(html, " "), " "));
                if (text.Length > 300000) throw new AppException(422, "Texto da fonte excede o limite de conferência.");
                return new(url, text, ExtractLinks(html, url, allowedDomains));
            }
            throw new AppException(422, "A fonte redirecionou muitas vezes.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ExamSourceAccessException("timeout", null, "A fonte demorou para responder; questão mantida fora das sessões."); }
        catch (HttpRequestException) { throw new ExamSourceAccessException("connection_error", null, "A fonte não pôde ser acessada para conferir a questão."); }
    }
    public static IReadOnlyList<PublicExamLink> ExtractLinks(string html, string pageUrl, IReadOnlyCollection<string> domains)
    {
        var result = new List<PublicExamLink>();
        foreach (Match match in Anchors().Matches(Scripts().Replace(html, " ")))
        {
            var href = WebUtility.HtmlDecode(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value);
            if (!Uri.TryCreate(new Uri(pageUrl), href, out var url) || !SourceDomainRules.Allows(url.AbsoluteUri, domains) ||
                result.Any(l => l.Url == url.AbsoluteUri)) continue;
            var title = WebUtility.HtmlDecode(Tags().Replace(match.Groups[4].Value, " ")).Trim();
            result.Add(new(title[..Math.Min(title.Length, 200)], url.AbsoluteUri));
            if (result.Count == 80) break;
        }
        return result;
    }
    public static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            if (addresses.Length == 0 || addresses.Any(ip => !IsPublic(ip))) throw new HttpRequestException("Destino não público.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try { await socket.ConnectAsync(new IPEndPoint(addresses[0], context.DnsEndPoint.Port), ct); return new NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        }
    };
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var b = address.GetAddressBytes();
        if (b.Length == 16) return (b[0] & 0xe0) == 0x20;
        return b[0] is not (0 or 10 or 127) && b[0] < 224 && !(b[0] == 169 && b[1] == 254) &&
            !(b[0] == 172 && b[1] is >= 16 and <= 31) && !(b[0] == 192 && b[1] == 168) &&
            !(b[0] == 100 && b[1] is >= 64 and <= 127);
    }
    [GeneratedRegex(@"<(?:script|style)\b[^>]*>[\s\S]*?</(?:script|style)>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Scripts();
    [GeneratedRegex(@"<[^>]*>", RegexOptions.NonBacktracking)]
    private static partial Regex Tags();
    [GeneratedRegex("<a\\b[^>]*?\\bhref\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))[^>]*>([\\s\\S]*?)</a\\s*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Anchors();
}
