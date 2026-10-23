using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using EstudaConcursos.Application;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace EstudaConcursos.Infrastructure;

public interface IChatGptIdentityValidator
{
    Task<ClaimsPrincipal> Validate(string idToken, string clientId, string nonce, CancellationToken ct);
    Task<string?> RevocationEndpoint(CancellationToken ct);
}

public sealed class ChatGptIdentityValidator(IHttpClientFactory clients) : IChatGptIdentityValidator
{
    private readonly ConfigurationManager<OpenIdConnectConfiguration> configuration = new(
        "https://auth.openai.com/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(),
        new HttpDocumentRetriever(clients.CreateClient("ChatGptAuth")) { RequireHttps = true });

    public async Task<ClaimsPrincipal> Validate(string idToken, string clientId, string nonce, CancellationToken ct)
    {
        var metadata = await configuration.GetConfigurationAsync(ct);
        var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true, IssuerSigningKeys = metadata.SigningKeys,
            RequireSignedTokens = true, ValidateIssuer = true, ValidIssuer = "https://auth.openai.com",
            ValidateAudience = true, ValidAudience = clientId, ValidateLifetime = true, RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(60), ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
        });
        if (!result.IsValid || result.ClaimsIdentity is null)
            throw new AppException(400, "A identidade retornada pelo ChatGPT não pôde ser validada. Inicie uma nova conexão.");
        var principal = new ClaimsPrincipal(result.ClaimsIdentity);
        var actualNonce = principal.FindFirstValue("nonce") ?? "";
        var authorizedParty = principal.FindFirstValue("azp");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(actualNonce), Encoding.UTF8.GetBytes(nonce)) ||
            string.IsNullOrEmpty(principal.FindFirstValue("sub")) ||
            (authorizedParty is not null && authorizedParty != clientId) ||
            (principal.FindAll("aud").Count() > 1 && authorizedParty != clientId))
            throw new AppException(400, "A identidade retornada não corresponde à tentativa de conexão. Tente novamente.");
        return principal;
    }

    public async Task<string?> RevocationEndpoint(CancellationToken ct)
    {
        var metadata = await configuration.GetConfigurationAsync(ct);
        var endpoint = metadata.RevocationEndpoint;
        return Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "auth.openai.com"
            ? uri.AbsoluteUri : null;
    }
}
