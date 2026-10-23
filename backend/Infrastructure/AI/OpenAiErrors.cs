using System.Text.Json;
using System.Text.RegularExpressions;
using EstudaConcursos.Application;

namespace EstudaConcursos.Infrastructure;

internal static partial class OpenAiErrors
{
    public static AppException FromResponse(HttpResponseMessage response, string content, AiOptions options)
    {
        string? code = null, type = null, parameter = null, message = null;
        try
        {
            using var json = JsonDocument.Parse(content);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                code = String(error, "code");
                type = String(error, "type");
                parameter = String(error, "param");
                message = String(error, "message");
            }
            else if (json.RootElement.ValueKind == JsonValueKind.Object)
                message = String(json.RootElement, "detail");
        }
        catch (JsonException) { /* HTML e corpos inválidos não são exibidos nem registrados. */ }
        var status = (int)response.StatusCode;
        var summary = code switch
        {
            "subscription_sharing_usage_limit_exceeded" => "O limite de uso do ChatGPT para sua conta ou este aplicativo foi atingido. Confira o uso nas configurações do ChatGPT antes de tentar novamente.",
            "subscription_sharing_user_not_eligible" => "O uso do plano ChatGPT não está disponível para a conta, o espaço de trabalho ou a política selecionados. Confira a conexão e a elegibilidade no ChatGPT.",
            "subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable" => "O ChatGPT não conseguiu verificar a disponibilidade do plano agora. Aguarde e tente novamente.",
            "subscription_sharing_unsupported_capability" => "O plano ChatGPT não aceita um recurso desta solicitação. Consulte o campo indicado nos detalhes da falha.",
            "subscription_sharing_invalid_user" => "O ChatGPT não validou esta conexão. Conecte novamente e consulte os detalhes se o problema continuar.",
            "subscription_sharing_route_not_supported" or "chatpass_v2_scope_not_authorized" or "chatpass_v2_invalid_authorization_context" => "Esta conexão não autoriza a solicitação pelo plano ChatGPT. Confira as permissões e os detalhes da falha.",
            "credit_balance_exhausted" or "insufficient_quota" when options.Provider == "ChatGpt" => "O saldo ou a cota disponível do ChatGPT não permite esta solicitação. Confira os limites e créditos nas configurações de uso do ChatGPT.",
            "credit_balance_exhausted" or "insufficient_quota" => "Os créditos ou a cota da API OpenAI acabaram. Confira o faturamento e adicione créditos antes de tentar novamente.",
            "context_length_exceeded" => "O conteúdo enviado excede o limite de contexto da IA. Reduza o documento ou escolha um modelo com maior capacidade.",
            "invalid_json_schema" => "A OpenAI rejeitou o formato de resposta solicitado pela aplicação. Consulte os detalhes da falha.",
            "model_not_found" when options.Provider == "ChatGpt" => "O modelo não está disponível para esta conta ChatGPT. Atualize o catálogo na página IA e ChatGPT e selecione um modelo disponível.",
            "model_not_found" => "O modelo configurado não foi encontrado ou sua conta não tem acesso a ele. Confira Ai:Model e as permissões do projeto OpenAI.",
            _ when type == "insufficient_quota" && options.Provider == "ChatGpt" => "O saldo ou a cota do ChatGPT não permite esta solicitação. Confira as configurações de uso do ChatGPT.",
            _ when type == "insufficient_quota" => "Os créditos ou a cota da API OpenAI acabaram. Confira o faturamento e adicione créditos antes de tentar novamente.",
            _ => status switch
            {
                401 when options.Provider == "ChatGpt" => "O ChatGPT recusou a conexão ou a permissão para usar o plano. Conecte novamente na página IA e ChatGPT.",
                401 => "A OpenAI recusou a chave de API. Confira a chave configurada e se ela continua ativa.",
                403 when options.Provider == "ChatGpt" => "O ChatGPT bloqueou esta solicitação por permissão ou política da conta. Confira os detalhes e a conexão selecionada.",
                403 => "A conta ou o projeto OpenAI não tem permissão para esta solicitação. Confira as permissões da chave e do modelo.",
                404 => "O recurso ou modelo solicitado não está disponível para a conta OpenAI. Confira a configuração do modelo.",
                429 => "O limite de requisições da OpenAI foi atingido. Aguarde e tente novamente.",
                400 or 422 => "A OpenAI recusou um parâmetro da solicitação. Consulte a mensagem e o campo indicados nos detalhes da falha.",
                >= 500 => "A OpenAI está temporariamente indisponível. Aguarde e tente novamente.",
                _ => "A OpenAI não concluiu a solicitação. Consulte os detalhes da falha."
            }
        };
        return Create(summary, options, response, code, type, parameter, message);
    }

    public static AppException Create(string summary, AiOptions options, HttpResponseMessage? response,
        string? code, string? type = null, string? parameter = null, string? message = null, int status = 502)
    {
        var requestId = response is not null && response.Headers.TryGetValues("x-request-id", out var values)
            ? values.FirstOrDefault() : null;
        return new AppException(status, summary, new ProviderErrorDetails(options.Provider == "ChatGpt" ? "ChatGPT" : "OpenAI", Clean(options.Model, options, 100) ?? "",
            response is null ? null : (int)response.StatusCode, Token(code, options), Token(type, options),
            Token(parameter, options), Token(requestId, options), Clean(message, options, 1200)));
    }

    private static string? Token(string? value, AiOptions options)
    {
        var clean = Clean(value, options, 200);
        return clean is not null && SafeToken().IsMatch(clean) ? clean : null;
    }

    private static string? Clean(string? value, AiOptions options, int limit)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!string.IsNullOrEmpty(options.ApiKey)) value = value.Replace(options.ApiKey, "[CHAVE_OCULTA]", StringComparison.Ordinal);
        value = ApiKey().Replace(value, "[CHAVE_OCULTA]");
        value = JwtToken().Replace(value, "[TOKEN_OCULTO]");
        value = Bearer().Replace(value, "Bearer [CHAVE_OCULTA]");
        value = Credentials().Replace(value, "$1[OCULTO]");
        value = Whitespace().Replace(value, " ").Trim();
        return value.Length > limit ? value[..limit] + "…" : value;
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"^[a-zA-Z0-9_.:/\[\]-]+$")]
    private static partial Regex SafeToken();
    [GeneratedRegex(@"sk-[a-zA-Z0-9_*-]+", RegexOptions.IgnoreCase)]
    private static partial Regex ApiKey();
    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}(?:\.[A-Za-z0-9_*.-]+)*")]
    private static partial Regex JwtToken();
    [GeneratedRegex(@"Bearer\s+\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Bearer();
    [GeneratedRegex(@"((?:password|senha|api[_-]?key)\s*[:=]\s*)[^\s;,]+", RegexOptions.IgnoreCase)]
    private static partial Regex Credentials();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
