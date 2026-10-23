namespace EstudaConcursos.Application;

public sealed record ProviderErrorDetails(string Provider, string Model, int? HttpStatus,
    string? Code, string? Type, string? Parameter, string? RequestId, string? Message);
