namespace EstudaConcursos.Application;

public sealed class AppException(int status, string message, ProviderErrorDetails? providerError = null) : Exception(message)
{
    public int Status { get; } = status;
    public ProviderErrorDetails? ProviderError { get; } = providerError;
}
