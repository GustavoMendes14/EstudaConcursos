namespace EstudaConcursos.Infrastructure;

public sealed class AiOptions
{
    public string Provider { get; set; } = "ApiKey";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "";
    public string ReasoningEffort { get; set; } = "high";
    public int RequestTimeoutSeconds { get; set; } = 240;
    public string[] AllowedSourceDomains { get; set; } = [];
    public bool Configured => !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Model);
}
