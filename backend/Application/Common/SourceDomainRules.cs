namespace EstudaConcursos.Application;

public static class SourceDomainRules
{
    public static string[] Parse(string? text)
    {
        var domains = (text ?? "").Split([',', ';', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToLowerInvariant()).Distinct().ToArray();
        if (domains.Length > 10 || domains.Any(x => x.Length > 253 || !x.Contains('.') ||
            Uri.CheckHostName(x) != UriHostNameType.Dns || x.EndsWith(".local") || x.EndsWith(".internal")))
            throw new AppException(400, "Informe até dez domínios públicos, sem https:// ou caminhos, separados por vírgula.");
        return domains;
    }
    public static bool Allows(string url, IReadOnlyCollection<string> domains) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo) && domains.Any(d => uri.Host.Equals(d, StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
}
