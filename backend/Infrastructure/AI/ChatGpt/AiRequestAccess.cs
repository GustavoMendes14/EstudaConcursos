using System.Security.Claims;
using EstudaConcursos.Application;
using Microsoft.Extensions.Options;

namespace EstudaConcursos.Infrastructure;

public sealed class AiUserContext(IHttpContextAccessor context)
{
    public string? BackgroundUserId { get; set; }
    public string? UserId => BackgroundUserId ?? context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
}

public sealed record AiCredentials(string Token, string Model, bool UsesChatGpt, CancellationToken SessionCancellation = default, string? ProfileId = null);

public sealed class AiRequestAccess(AiUserContext user, ChatGptConnection chatGpt, IOptions<AiOptions> options)
{
    private AiCredentials? selected;
    private readonly SemaphoreSlim selectionGate = new(1, 1);
    public bool Configured => user.UserId is { } id ? chatGpt.Ready(id) : options.Value.Provider == "ApiKey" && options.Value.Configured;
    public string Model => selected?.Model ?? (user.UserId is { } id ? chatGpt.SelectedModel(id) ?? options.Value.Model : options.Value.Model);
    public async Task<AiCredentials> Get(CancellationToken ct)
    {
        await selectionGate.WaitAsync(ct);
        try
        {
            if (selected is { UsesChatGpt: false }) return selected;
            if (user.UserId is { } id)
                return selected = selected is null ? await chatGpt.Credentials(id, ct)
                    : await chatGpt.Credentials(id, ct, selected.ProfileId, selected.Model);
            if (options.Value.Provider == "ApiKey") return selected = new(options.Value.ApiKey, options.Value.Model, false);
            throw new AppException(409, "Conecte uma conta ChatGPT na página IA e ChatGPT antes de usar a IA.");
        }
        finally { selectionGate.Release(); }
    }
}
