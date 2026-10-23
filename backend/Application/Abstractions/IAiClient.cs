namespace EstudaConcursos.Application.Abstractions;

public interface IAiClient
{
    bool Configured
    {
        get;
    }
    string Model
    {
        get;
    }
    IReadOnlyCollection<string> AllowedSourceDomains
    {
        get;
    }
    Task<T> Structured<T>(string instructions, object data, object schema, CancellationToken ct, bool search = false,
        IReadOnlyCollection<string>? searchDomains = null);
}
