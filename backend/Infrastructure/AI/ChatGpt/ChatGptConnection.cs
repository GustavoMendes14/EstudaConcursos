using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace EstudaConcursos.Infrastructure;

public sealed class ChatGptConnection(ChatGptStore store, IHttpClientFactory clients, IChatGptIdentityValidator identity,
    IOptions<AiOptions> ai, IOptions<ChatGptOptions> configuration, TimeProvider? time = null) : IChatGptConnection
{
    private DateTimeOffset Now => (time ?? TimeProvider.System).GetUtcNow();
    private const string TokenEndpoint = "https://auth.openai.com/api/accounts/oauth/token";
    private const string Resource = "https://api.openai.com/v1";
    private const string Scopes = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private readonly ConcurrentDictionary<string, Pending> pending = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> sessions = new();
    private sealed record Pending(string UserId, string? ProfileId, string? ClientId, string Verifier, string Nonce, string RedirectUri, DateTimeOffset ExpiresAt);

    public ChatGptStatus Status(string userId)
    {
        var state = store.Read(userId);
        return new(store.Source(state), Ready(userId), ai.Value.Configured, state.ActiveProfileId,
            state.Profiles.Select(p => new ChatGptProfileResponse(p.Id, "Conexão " + p.Id[..6], p.Email, p.Connected,
                p.PlanEnabled, p.Model, p.Models)).ToArray(), state.LastError);
    }

    public bool Ready(string userId)
    {
        var state = store.Read(userId);
        if (store.Source(state) == "ApiKey") return ai.Value.Configured;
        var profile = state.Profiles.SingleOrDefault(p => p.Id == state.ActiveProfileId);
        return profile is { Connected: true, PlanEnabled: true } && profile.Models.Any(m => m.Id == profile.Model) &&
            (profile.ExpiresAt > Now || !string.IsNullOrEmpty(profile.RefreshToken));
    }

    public string? SelectedModel(string userId)
    {
        var state = store.Read(userId);
        return store.Source(state) == "ApiKey" ? ai.Value.Model : state.Profiles.SingleOrDefault(p => p.Id == state.ActiveProfileId)?.Model;
    }

    public async Task<ChatGptConnectResponse> Connect(string userId, ChatGptConnectInput input, CancellationToken ct)
    {
        if (!Uri.TryCreate(configuration.Value.RedirectUri, UriKind.Absolute, out var redirect) || redirect.Scheme != "http" ||
            redirect.Host != "127.0.0.1" || redirect.AbsolutePath != "/api/chatgpt/callback" || redirect.Query.Length > 0 || redirect.Fragment.Length > 0)
            throw new AppException(503, "O retorno do ChatGPT precisa usar http://127.0.0.1:PORTA/api/chatgpt/callback na API local.");
        await store.Gate(userId).WaitAsync(ct);
        try
        {
            var state = store.Read(userId);
            var profile = input.ProfileId is null ? null : Require(state, input.ProfileId);
            if (profile is null && state.Profiles.Count >= 10)
                throw new AppException(409, "O limite de conexões locais foi atingido. Reutilize uma conexão existente.");
            foreach (var item in pending.Where(p => p.Value.UserId == userId || p.Value.ExpiresAt <= Now))
                pending.TryRemove(item.Key, out _);
            var stateKey = Random();
            var verifier = Random();
            var nonce = Random();
            pending[stateKey] = new(userId, profile?.Id, profile?.ClientId, verifier, nonce, redirect.AbsoluteUri, Now.AddMinutes(10));
            state.LastError = null;
            store.Save(userId, state);
            var parameters = new Dictionary<string, string?>
            {
                ["client_id"] = profile?.ClientId ?? "dynamic_agent_client", ["response_type"] = "code",
                ["redirect_uri"] = redirect.AbsoluteUri, ["scope"] = Scopes, ["resource"] = Resource,
                ["state"] = stateKey, ["nonce"] = nonce, ["code_challenge_method"] = "S256",
                ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
                ["ext_agent_host_id"] = store.HostId()
            };
            if (profile is null) parameters["agent_name_hint"] = "EstudaConcursos";
            else
            {
                parameters["login_hint"] = profile.Email;
                // Reconsentimento só quando o usuário inicia explicitamente este fluxo.
                if (!profile.PlanEnabled) parameters["prompt"] = "consent";
            }
            return new(QueryHelpers.AddQueryString("https://auth.openai.com/api/accounts/authorize", parameters));
        }
        finally { store.Gate(userId).Release(); }
    }

    public async Task<bool> Complete(ChatGptCallback input, CancellationToken ct)
    {
        if (input.State is null || !pending.TryRemove(input.State, out var attempt) || attempt.ExpiresAt <= Now)
            throw new AppException(400, "Esta tentativa de conexão expirou ou já foi utilizada. Inicie novamente pela página IA e ChatGPT.");
        await store.Gate(attempt.UserId).WaitAsync(ct);
        try
        {
            var state = store.Read(attempt.UserId);
            try
            {
                if (input.Error is not null)
                    throw new AppException(400, input.Error == "access_denied" ? "A conexão com o ChatGPT foi cancelada. Autorize o uso do plano para habilitar a IA." : "O ChatGPT não concluiu a autorização. Inicie uma nova tentativa.");
                var clientId = attempt.ClientId ?? input.ClientId;
                if (clientId is null || !Regex.IsMatch(clientId, "^oaiapp_[A-Za-z0-9_-]{1,200}$") ||
                    (attempt.ClientId is not null && input.ClientId is not null && input.ClientId != attempt.ClientId) || string.IsNullOrWhiteSpace(input.Code))
                    throw new AppException(400, "O retorno do ChatGPT não contém uma conexão válida. Inicie novamente.");
                var profile = attempt.ProfileId is null ? new ChatGptProfile { ClientId = clientId } : Require(state, attempt.ProfileId);
                if (attempt.ProfileId is null) state.Profiles.Add(profile);
                // Retém o ID emitido, inclusive se o código expirar antes da troca.
                store.Save(attempt.UserId, state);
                using var tokens = await Exchange(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = input.Code,
                    ["code_verifier"] = attempt.Verifier, ["redirect_uri"] = attempt.RedirectUri, ["resource"] = Resource
                }, ct);
                var idToken = Required(tokens.RootElement, "id_token");
                var principal = await identity.Validate(idToken, clientId, attempt.Nonce, ct);
                if (profile.Subject.Length > 0 && profile.Subject != principal.FindFirstValue("sub"))
                    throw new AppException(400, "A conta retornada é diferente da conexão selecionada. Adicione outra conexão para usar essa conta.");
                var next = new ChatGptProfile
                {
                    Id = profile.Id, ClientId = clientId, Subject = principal.FindFirstValue("sub")!,
                    Email = principal.FindFirstValue("email"), Model = profile.Model, Models = profile.Models, IdToken = idToken
                };
                ApplyTokens(next, tokens.RootElement, requireScope: true);
                state.Profiles[state.Profiles.FindIndex(p => p.Id == profile.Id)] = next;
                state.ActiveProfileId ??= next.Id;
                state.Source = "ChatGpt";
                state.LastError = null;
                store.Save(attempt.UserId, state);
                if (!next.PlanEnabled)
                {
                    state.LastError = "A conta foi conectada, mas o uso do plano ChatGPT não foi autorizado. Conecte novamente e permita o uso do plano.";
                    store.Save(attempt.UserId, state);
                    return false;
                }
                await LoadModels(next, ct);
                state.ActiveProfileId = next.Id;
                store.Save(attempt.UserId, state);
                return true;
            }
            catch (ChatGptGrantException)
            {
                state.LastError = "O código de autorização expirou ou foi utilizado. Conecte novamente para obter um novo código.";
                store.Save(attempt.UserId, state);
                return false;
            }
            catch (AppException error)
            {
                state.LastError = error.Message;
                store.Save(attempt.UserId, state);
                return false;
            }
            catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException || error is OperationCanceledException && !ct.IsCancellationRequested)
            {
                state.LastError = "Não foi possível concluir a conexão com o ChatGPT. Tente novamente; a conexão anterior foi preservada.";
                store.Save(attempt.UserId, state);
                return false;
            }
        }
        finally { store.Gate(attempt.UserId).Release(); }
    }

    public async Task<ChatGptStatus> Preferences(string userId, ChatGptPreferenceInput input, CancellationToken ct)
    {
        if (input.Source is not ("ChatGpt" or "ApiKey")) throw new AppException(400, "Selecione ChatGPT ou API key.");
        await store.Gate(userId).WaitAsync(ct);
        try
        {
            var state = store.Read(userId);
            if (input.Source == "ApiKey" && !ai.Value.Configured) throw new AppException(409, "A chave e o modelo da API ainda não estão configurados no servidor.");
            if (input.ProfileId is not null)
            {
                var profile = Require(state, input.ProfileId);
                if (input.Model is not null)
                {
                    if (!profile.Models.Any(m => m.Id == input.Model)) throw new AppException(400, "Escolha um modelo disponível para esta conexão.");
                    profile.Model = input.Model;
                }
                state.ActiveProfileId = profile.Id;
            }
            state.Source = input.Source;
            state.LastError = null;
            store.Save(userId, state);
            return Status(userId);
        }
        finally { store.Gate(userId).Release(); }
    }

    public async Task<ChatGptStatus> RefreshModels(string userId, ChatGptProfileInput input, CancellationToken ct)
    {
        await store.Gate(userId).WaitAsync(ct);
        try
        {
            var state = store.Read(userId);
            var profile = Require(state, input.ProfileId);
            await EnsureAccess(userId, state, profile, ct);
            await LoadModels(profile, ct);
            state.LastError = null;
            store.Save(userId, state);
            return Status(userId);
        }
        finally { store.Gate(userId).Release(); }
    }

    public async Task<AiCredentials> Credentials(string userId, CancellationToken ct, string? selectedProfileId = null, string? selectedModel = null)
    {
        await store.Gate(userId).WaitAsync(ct);
        try
        {
            var state = store.Read(userId);
            if (selectedProfileId is null && store.Source(state) == "ApiKey") return new(ai.Value.ApiKey, ai.Value.Model, false);
            var profileId = selectedProfileId ?? state.ActiveProfileId;
            var profile = profileId is null ? null : Require(state, profileId);
            var model = selectedModel ?? profile?.Model;
            if (profile is null || !profile.PlanEnabled || !profile.Models.Any(m => m.Id == model))
                throw new AppException(409, "Conecte sua conta ChatGPT e selecione um modelo na página IA e ChatGPT.");
            await EnsureAccess(userId, state, profile, ct);
            var session = sessions.GetOrAdd(userId + ":" + profile.Id, _ => new());
            return new(profile.AccessToken, model!, true, session.Token, profile.Id);
        }
        finally { store.Gate(userId).Release(); }
    }

    private async Task EnsureAccess(string userId, ChatGptUserState state, ChatGptProfile profile, CancellationToken ct)
    {
        if (!profile.Connected || !profile.PlanEnabled) throw new AppException(409, "Conecte o ChatGPT e autorize o uso do plano antes de continuar.");
        if (profile.ExpiresAt > Now.AddMinutes(2) ||
            profile.EarliestRefreshAt > Now && profile.ExpiresAt > Now) return;
        if (string.IsNullOrEmpty(profile.RefreshToken)) throw new AppException(401, "A conexão do ChatGPT expirou. Conecte novamente na página IA e ChatGPT.");
        try
        {
            using var response = await Exchange(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = profile.ClientId,
                ["refresh_token"] = profile.RefreshToken, ["resource"] = Resource
            }, ct);
            ApplyTokens(profile, response.RootElement, requireScope: false);
            if (!profile.PlanEnabled) throw new AppException(403, "O ChatGPT não autorizou o uso do plano nesta conexão. Conecte novamente.");
            store.Save(userId, state);
        }
        catch (ChatGptGrantException)
        {
            ClearTokens(userId, profile);
            state.LastError = "A conexão do ChatGPT expirou ou foi revogada. Conecte novamente.";
            store.Save(userId, state);
            throw new AppException(401, state.LastError);
        }
    }

    private async Task<JsonDocument> Exchange(Dictionary<string, string> fields, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint) { Content = new FormUrlEncodedContent(fields) };
        using var response = await clients.CreateClient("ChatGptAuth").SendAsync(request, ct);
        var content = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            string? code = null;
            try { using var error = JsonDocument.Parse(content); code = Text(error.RootElement, "error"); } catch (JsonException) { }
            if (code is "invalid_grant" or "invalid_refresh_token" or "token_expired" or "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused")
                throw new ChatGptGrantException();
            throw new AppException(502, "O ChatGPT não autorizou a troca de credenciais. Inicie uma nova conexão ou tente novamente mais tarde.");
        }
        return JsonDocument.Parse(content);
    }

    private void ApplyTokens(ChatGptProfile profile, JsonElement tokens, bool requireScope)
    {
        var accessToken = Required(tokens, "access_token");
        if (!string.Equals(Required(tokens, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase) ||
            !tokens.TryGetProperty("expires_in", out var expires) || !expires.TryGetInt32(out var seconds) || seconds <= 0 || seconds > 86400)
            throw new AppException(502, "O ChatGPT retornou credenciais incompletas. Inicie uma nova conexão.");
        var scope = Text(tokens, "scope");
        if (scope is null && requireScope) profile.Scopes = [];
        else if (scope is not null) profile.Scopes = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        profile.AccessToken = accessToken;
        profile.RefreshToken = Text(tokens, "refresh_token") ?? profile.RefreshToken;
        profile.ExpiresAt = Now.AddSeconds(seconds);
        profile.EarliestRefreshAt = tokens.TryGetProperty("earliest_refresh_at", out var earliest) && earliest.ValueKind == JsonValueKind.Number && earliest.TryGetInt64(out var timestamp)
            ? DateTimeOffset.FromUnixTimeSeconds(timestamp) : null;
    }

    private async Task LoadModels(ChatGptProfile profile, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Resource + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.AccessToken);
        using var response = await clients.CreateClient("ChatGptAuth").SendAsync(request, ct);
        var content = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw OpenAiErrors.FromResponse(response, content, new AiOptions { ApiKey = profile.AccessToken, Provider = "ChatGpt", Model = profile.Model ?? ai.Value.Model });
        using var json = JsonDocument.Parse(content);
        if (!json.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
            throw new AppException(502, "O catálogo de modelos do ChatGPT não pôde ser lido. Atualize os modelos ou conecte novamente.");
        profile.Models = models.EnumerateArray().Where(m => Text(m, "visibility") == "list" && !string.IsNullOrWhiteSpace(Text(m, "slug")))
            .Select(m => new ChatGptModel(Text(m, "slug")!, Text(m, "display_name") ?? Text(m, "slug")!)).Take(100).ToList();
        if (!profile.Models.Any(m => m.Id == profile.Model))
            profile.Model = profile.Models.Any(m => m.Id == ai.Value.Model) ? ai.Value.Model : null;
    }

    public async Task<ChatGptDisconnectResponse> Disconnect(string userId, ChatGptProfileInput input, CancellationToken ct)
    {
        await store.Gate(userId).WaitAsync(ct);
        try
        {
            var state = store.Read(userId);
            var profile = Require(state, input.ProfileId);
            var revoked = string.IsNullOrEmpty(profile.RefreshToken);
            if (!revoked)
                try
                {
                    var endpoint = await identity.RevocationEndpoint(ct);
                    if (endpoint is not null)
                    {
                        for (var attempt = 0; attempt < 2; attempt++)
                        {
                            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
                            {
                                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                                {
                                    ["token"] = profile.RefreshToken!, ["token_type_hint"] = "refresh_token", ["client_id"] = profile.ClientId
                                })
                            };
                            using var response = await clients.CreateClient("ChatGptAuth").SendAsync(request, ct);
                            revoked = response.IsSuccessStatusCode;
                            if (revoked || (int)response.StatusCode < 500) break;
                            if (attempt == 0) await Task.Delay(250, ct);
                        }
                    }
                }
                catch (Exception error) when (error is HttpRequestException or OperationCanceledException or InvalidOperationException) { revoked = false; }
            ClearTokens(userId, profile);
            state.LastError = null;
            foreach (var attempt in pending.Where(p => p.Value.UserId == userId && p.Value.ProfileId == profile.Id)) pending.TryRemove(attempt.Key, out _);
            store.Save(userId, state);
            return new(revoked, revoked ? "ChatGPT desconectado. A aplicação deixou de usar esta conexão."
                : "Conexão removida da aplicação, mas a revogação remota não foi confirmada. Desconecte o aplicativo também nas configurações do ChatGPT.");
        }
        finally { store.Gate(userId).Release(); }
    }

    private void ClearTokens(string userId, ChatGptProfile profile)
    {
        if (sessions.TryRemove(userId + ":" + profile.Id, out var session)) { session.Cancel(); session.Dispose(); }
        profile.AccessToken = "";
        profile.RefreshToken = null;
        profile.IdToken = null;
        profile.Scopes = [];
    }
    private static ChatGptProfile Require(ChatGptUserState state, string id) =>
        state.Profiles.SingleOrDefault(p => p.Id == id) ?? throw new AppException(404, "Conexão ChatGPT não encontrada.");
    private static string Random() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static string Required(JsonElement element, string name) => Text(element, name) is { Length: > 0 } value ? value : throw new AppException(502, "O ChatGPT retornou credenciais incompletas. Conecte novamente.");
    private sealed class ChatGptGrantException : Exception;
}
