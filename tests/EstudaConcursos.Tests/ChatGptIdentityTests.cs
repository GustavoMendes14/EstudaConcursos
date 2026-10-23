using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using EstudaConcursos.Application;
using EstudaConcursos.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class ChatGptIdentityTests
{
    [Theory]
    [InlineData("valid")]
    [InlineData("nonce")]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("expired")]
    [InlineData("signature")]
    [InlineData("authorized-party")]
    public async Task IdentityRequiresTrustedSignatureIssuerAudienceLifetimeAndNonce(string scenario)
    {
        using var signingKey = RSA.Create(2048);
        using var wrongKey = RSA.Create(2048);
        using var handler = new Discovery(signingKey);
        var validator = new ChatGptIdentityValidator(handler);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = scenario == "issuer" ? "https://untrusted.example.invalid" : "https://auth.openai.com",
            Audience = scenario == "audience" ? "oaiapp_other" : "oaiapp_fixture",
            NotBefore = DateTime.UtcNow.AddMinutes(-10),
            Expires = DateTime.UtcNow.AddMinutes(scenario == "expired" ? -3 : 10),
            Claims = new Dictionary<string, object> { ["sub"] = "fixture-subject", ["nonce"] = scenario == "nonce" ? "wrong" : "fixture-nonce", ["azp"] = scenario == "authorized-party" ? "oaiapp_wrong" : "oaiapp_fixture" },
            SigningCredentials = new(new RsaSecurityKey(scenario == "signature" ? wrongKey : signingKey) { KeyId = "fixture" }, SecurityAlgorithms.RsaSha256)
        });
        if (scenario == "valid")
        {
            var identity = await validator.Validate(token, "oaiapp_fixture", "fixture-nonce", default);
            Assert.Equal("fixture-subject", identity.FindFirst("sub")!.Value);
            Assert.Equal("https://auth.openai.com/revoke", await validator.RevocationEndpoint(default));
        }
        else await Assert.ThrowsAsync<AppException>(() => validator.Validate(token, "oaiapp_fixture", "fixture-nonce", default));
    }

    private sealed class Discovery(RSA signingKey) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            object data;
            if (request.RequestUri!.AbsolutePath.EndsWith("/jwks"))
            {
                var key = signingKey.ExportParameters(false);
                data = new { keys = new[] { new { kty = "RSA", kid = "fixture", alg = "RS256", use = "sig", n = WebEncoders.Base64UrlEncode(key.Modulus!), e = WebEncoders.Base64UrlEncode(key.Exponent!) } } };
            }
            else data = new
            {
                issuer = "https://auth.openai.com", authorization_endpoint = "https://auth.openai.com/api/accounts/authorize",
                token_endpoint = "https://auth.openai.com/api/accounts/oauth/token", jwks_uri = "https://auth.openai.com/jwks",
                revocation_endpoint = "https://auth.openai.com/revoke", id_token_signing_alg_values_supported = new[] { "RS256" }
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(data) });
        }
    }
}
