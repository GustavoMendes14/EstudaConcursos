namespace EstudaConcursos.Application;

public static class Guard
{
    public static string Text(string? value, string name, int max = 150, int min = 1)
    {
        value = value?.Trim();
        if (value is null || value.Length < min || value.Length > max)
            throw new AppException(400, $"{name}: informe entre {min} e {max} caracteres.");
        return value;
    }
    public static string HttpUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new AppException(400, "Informe uma URL HTTPS válida para a fonte.");
        return uri.AbsoluteUri;
    }
}
