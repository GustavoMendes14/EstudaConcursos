using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class ChatGptTests
{
    [Fact]
    public async Task OAuthBindsOwnerStateNoncePkceAndPersistsProtectedCredentials()
    {
        using var f = new Fixture();
        var begin = await f.Connection.Connect("alice", new(), default);
        var query = QueryHelpers.ParseQuery(new Uri(begin.AuthorizationUrl).Query);
        Assert.Equal("dynamic_agent_client", query["client_id"]);
        Assert.Equal("EstudaConcursos", query["agent_name_hint"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("http://127.0.0.1:5150/api/chatgpt/callback", query["redirect_uri"]);
        Assert.True(await f.Connection.Complete(new(query["state"], "fixture-code", "oaiapp_fixture", null), default));
        Assert.Equal(query["nonce"].ToString(), f.Identity.Nonce);
        Assert.Equal(query["code_challenge"].ToString(), WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(f.Http.Forms[0]["code_verifier"]))));
        Assert.Equal(query["redirect_uri"].ToString(), f.Http.Forms[0]["redirect_uri"]);
        Assert.Equal("oaiapp_fixture", f.Http.Forms[0]["client_id"]);
        Assert.True(f.Connection.Status("alice").Ready);
        Assert.Empty(f.Connection.Status("bob").Profiles);
        Assert.False(f.Connection.Ready("bob"));
        var safe = JsonSerializer.Serialize(f.Connection.Status("alice"));
        Assert.DoesNotContain("fixture-access", safe);
        Assert.DoesNotContain("fixture-refresh", safe);
        var file = Directory.GetFiles(f.Root, "*.protected", SearchOption.AllDirectories).Single();
        Assert.DoesNotContain("fixture-access", File.ReadAllText(file));
        Assert.DoesNotContain("fixture-refresh", File.ReadAllText(file));
        var reloaded = new ChatGptStore(f.Environment, DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(f.Root, "keys"))), f.Options);
        Assert.Equal("fixture-access", reloaded.Read("alice").Profiles.Single().AccessToken);
        Assert.Equal(f.Store.HostId(), reloaded.HostId());
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => f.Connection.Complete(new(query["state"], "fixture-code", "oaiapp_fixture", null), default))).Status);
        Assert.Single(f.Http.Forms);
    }

    [Fact]
    public async Task ExpiredAndUnknownStatesNeverExchangeCodes()
    {
        using var f = new Fixture();
        var begin = await f.Connection.Connect("alice", new(), default);
        var state = QueryHelpers.ParseQuery(new Uri(begin.AuthorizationUrl).Query)["state"].ToString();
        await Assert.ThrowsAsync<AppException>(() => f.Connection.Complete(new("unknown", "code", "oaiapp_fixture", null), default));
        f.Clock.Now = f.Clock.Now.AddMinutes(11);
        await Assert.ThrowsAsync<AppException>(() => f.Connection.Complete(new(state, "code", "oaiapp_fixture", null), default));
        Assert.Empty(f.Http.Forms);
    }

    [Fact]
    public async Task DeniedOrMissingPlanPermissionNeverEnablesInference()
    {
        using var f = new Fixture();
        var begin = await f.Connection.Connect("alice", new(), default);
        var state = QueryHelpers.ParseQuery(new Uri(begin.AuthorizationUrl).Query)["state"].ToString();
        Assert.False(await f.Connection.Complete(new(state, null, null, "access_denied"), default));
        Assert.Empty(f.Http.Forms);
        f.Http.Scope = "openid profile email";
        await f.Complete("alice");
        Assert.False(f.Connection.Status("alice").Ready);
        Assert.False(f.Connection.Status("alice").Profiles.Single().PlanEnabled);
        Assert.Equal(0, f.Http.CatalogCalls);
        await Assert.ThrowsAsync<AppException>(() => f.Connection.Credentials("alice", default));
    }

    [Fact]
    public async Task ReauthorizationRejectsClientAndIdentityChangesAndReusesHost()
    {
        using var f = new Fixture();
        await f.Complete("alice");
        var profile = f.Store.Read("alice").Profiles.Single();
        var begin = await f.Connection.Connect("alice", new(profile.Id), default);
        var query = QueryHelpers.ParseQuery(new Uri(begin.AuthorizationUrl).Query);
        Assert.Equal("oaiapp_fixture", query["client_id"]);
        Assert.False(query.ContainsKey("agent_name_hint"));
        Assert.Equal(f.Store.HostId(), query["ext_agent_host_id"]);
        Assert.False(await f.Connection.Complete(new(query["state"], "code", "oaiapp_other", null), default));
        Assert.Equal("fixture-access", f.Store.Read("alice").Profiles.Single().AccessToken);
        f.Identity.Subject = "different-subject";
        begin = await f.Connection.Connect("alice", new(profile.Id), default);
        query = QueryHelpers.ParseQuery(new Uri(begin.AuthorizationUrl).Query);
        Assert.False(await f.Connection.Complete(new(query["state"], "code", null, null), default));
        Assert.Equal("fixture-subject", f.Store.Read("alice").Profiles.Single().Subject);
        Assert.Equal("fixture-access", f.Store.Read("alice").Profiles.Single().AccessToken);
    }

    [Fact]
    public async Task RefreshIsSerializedAndTerminalRevocationDoesNotFallBackToPaidApi()
    {
        using var f = new Fixture();
        f.Seed("alice", expired: true);
        var credentials = await Task.WhenAll(f.Connection.Credentials("alice", default), f.Connection.Credentials("alice", default));
        Assert.All(credentials, c => Assert.Equal("rotated-access", c.Token));
        Assert.Single(f.Http.Forms);
        Assert.Equal("fixture-refresh", f.Http.Forms[0]["refresh_token"]);
        Assert.Equal("rotated-refresh", f.Store.Read("alice").Profiles.Single().RefreshToken);
        var state = f.Store.Read("alice");
        state.Profiles.Single().ExpiresAt = f.Clock.Now.AddMinutes(-1); f.Store.Save("alice", state);
        f.Http.InvalidGrant = true;
        await Assert.ThrowsAsync<AppException>(() => f.Connection.Credentials("alice", default));
        Assert.False(f.Connection.Ready("alice"));
        Assert.Equal("ChatGpt", f.Connection.Status("alice").Source);
        Assert.Empty(f.Store.Read("alice").Profiles.Single().AccessToken);
        Assert.DoesNotContain(f.Options.Value.ApiKey, credentials.Select(c => c.Token));
    }

    [Fact]
    public async Task DisconnectClearsTokensCancelsRequestsAndPreservesClientMapping()
    {
        using var f = new Fixture();
        f.Seed("alice");
        var credentials = await f.Connection.Credentials("alice", default);
        var profile = f.Store.Read("alice").Profiles.Single();
        f.Http.RevocationStatus = HttpStatusCode.BadGateway;
        var result = await f.Connection.Disconnect("alice", new(profile.Id), default);
        Assert.False(result.RemoteRevoked);
        Assert.Contains("não foi confirmada", result.Message);
        Assert.Equal(2, f.Http.RevokeCalls);
        Assert.True(credentials.SessionCancellation.IsCancellationRequested);
        Assert.False(f.Connection.Ready("alice"));
        var saved = f.Store.Read("alice").Profiles.Single();
        Assert.Null(saved.RefreshToken); Assert.Null(saved.IdToken); Assert.Empty(saved.AccessToken);
        Assert.Equal("oaiapp_fixture", saved.ClientId);
        Assert.Equal("ChatGpt", f.Connection.Status("alice").Source);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => f.Connection.Disconnect("bob", new(profile.Id), default))).Status);
    }

    [Theory]
    [InlineData("complete", true, null)]
    [InlineData("interrupted", false, "stream_interrupted")]
    [InlineData("limited", false, "subscription_sharing_usage_limit_exceeded")]
    public async Task PlanRequestsUseSupportedBodyAndOnlyAcceptCompletedStreams(string outcome, bool success, string? expectedCode)
    {
        using var f = new Fixture();
        f.Seed("alice");
        using var handler = new InferenceHandler(outcome);
        using var http = new HttpClient(handler);
        var context = new AiUserContext(new HttpContextAccessor()) { BackgroundUserId = "alice" };
        var client = new OpenAiClient(http, f.Options, access: new AiRequestAccess(context, f.Connection, f.Options));
        if (success)
            Assert.Equal("ok", (await client.Structured<Dictionary<string, string>>("fixture", new { document = "fixture" }, new { }, default))["answer"]);
        else
        {
            var error = await Assert.ThrowsAsync<AppException>(() => client.Structured<object>("fixture", new { }, new { }, default));
            Assert.Equal(expectedCode, error.ProviderError!.Code);
            Assert.Equal("ChatGPT", error.ProviderError.Provider);
        }
        Assert.Equal("fixture-access", handler.Bearer);
        Assert.True(handler.Body.GetProperty("stream").GetBoolean());
        Assert.False(handler.Body.GetProperty("store").GetBoolean());
        Assert.Equal(JsonValueKind.Array, handler.Body.GetProperty("input").ValueKind);
        Assert.False(handler.Body.TryGetProperty("max_output_tokens", out _));
        Assert.Equal(1, handler.Calls);
        Assert.Equal("ChatGpt", f.Connection.Status("alice").Source);
    }

    [Fact]
    public async Task ARunningWorkflowRetainsItsBillingSourceAndModelAcrossPreferenceChanges()
    {
        using var f = new Fixture();
        f.Seed("alice");
        var context = new AiUserContext(new HttpContextAccessor()) { BackgroundUserId = "alice" };
        var access = new AiRequestAccess(context, f.Connection, f.Options);
        var first = await access.Get(default);
        await f.Connection.Preferences("alice", new("ApiKey"), default);
        var second = await access.Get(default);
        Assert.True(second.UsesChatGpt);
        Assert.Equal(first.Model, second.Model);
        Assert.Equal(first.ProfileId, second.ProfileId);
        Assert.Equal(first.Model, access.Model);
        var nextWorkflow = new AiRequestAccess(context, f.Connection, f.Options);
        Assert.False((await nextWorkflow.Get(default)).UsesChatGpt);
    }
    [Fact]
    public async Task NoConnectedPlanDoesNotUseConfiguredApiKeyUntilExplicitlySelected()
    {
        using var f = new Fixture();
        using var handler = new InferenceHandler("complete");
        using var http = new HttpClient(handler);
        var context = new AiUserContext(new HttpContextAccessor()) { BackgroundUserId = "alice" };
        var client = new OpenAiClient(http, f.Options, access: new AiRequestAccess(context, f.Connection, f.Options));
        Assert.False(client.Configured);
        await Assert.ThrowsAsync<AppException>(() => client.Structured<object>("fixture", new { }, new { }, default));
        Assert.Equal(0, handler.Calls);
        await f.Connection.Preferences("alice", new("ApiKey"), default);
        Assert.True(client.Configured);
        Assert.Equal("fixture-api-key", (await f.Connection.Credentials("alice", default)).Token);
    }

    public sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "estuda-chatgpt-tests-" + Guid.NewGuid().ToString("N"));
        public HostingEnvironment Environment { get; }
        public IOptions<AiOptions> Options { get; } = Microsoft.Extensions.Options.Options.Create(new AiOptions { Provider = "ChatGpt", ApiKey = "fixture-api-key", Model = "gpt-6.1-sol" });
        public FakeHttp Http { get; } = new();
        public FakeIdentity Identity { get; } = new();
        public TestClock Clock { get; } = new();
        public ChatGptStore Store { get; }
        public ChatGptConnection Connection { get; }
        public Fixture()
        {
            Environment = new HostingEnvironment { ContentRootPath = Root, EnvironmentName = "Testing" };
            Store = new(Environment, DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(Root, "keys"))), Options);
            Connection = new(Store, Http, Identity, Options, Microsoft.Extensions.Options.Options.Create(new ChatGptOptions()), Clock);
        }
        public async Task Complete(string user)
        {
            var begin = await Connection.Connect(user, new(), default);
            var state = QueryHelpers.ParseQuery(new Uri(begin.AuthorizationUrl).Query)["state"].ToString();
            await Connection.Complete(new(state, "fixture-code", "oaiapp_fixture", null), default);
        }
        public void Seed(string user, bool expired = false) => Store.Save(user, new ChatGptUserState
        {
            Source = "ChatGpt", ActiveProfileId = "fixture-profile", Profiles = [new ChatGptProfile
            {
                Id = "fixture-profile", ClientId = "oaiapp_fixture", Subject = "fixture-subject", Email = "fixture@example.invalid",
                AccessToken = "fixture-access", RefreshToken = "fixture-refresh", IdToken = "fixture-id",
                Scopes = ["chatgpt.tokens.use.direct", "resource.invoke"], ExpiresAt = Clock.Now.AddMinutes(expired ? -1 : 55),
                Model = "gpt-6.1-sol", Models = [new("gpt-6.1-sol", "GPT-6.1 Sol")]
            }]
        });
        public void Dispose()
        {
            Http.Dispose();
            if (Path.GetFullPath(Root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) && Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }

    public sealed class TestClock : TimeProvider { public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow; public override DateTimeOffset GetUtcNow() => Now; }
    public sealed class FakeIdentity : IChatGptIdentityValidator
    {
        public string Subject { get; set; } = "fixture-subject";
        public string? Nonce { get; private set; }
        public Task<ClaimsPrincipal> Validate(string idToken, string clientId, string nonce, CancellationToken ct)
        {
            Nonce = nonce;
            return Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity([new("sub", Subject), new("email", "fixture@example.invalid")])));
        }
        public Task<string?> RevocationEndpoint(CancellationToken ct) => Task.FromResult<string?>("https://auth.openai.com/revoke");
    }
    public sealed class FakeHttp : HttpMessageHandler, IHttpClientFactory
    {
        public List<Dictionary<string, string>> Forms { get; } = [];
        public int CatalogCalls { get; private set; }
        public int RevokeCalls { get; private set; }
        public bool InvalidGrant { get; set; }
        public string Scope { get; set; } = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
        public HttpStatusCode RevocationStatus { get; set; } = HttpStatusCode.OK;
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/models"))
            {
                CatalogCalls++;
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { models = new[] { new { slug = "gpt-6.1-sol", display_name = "GPT-6.1 Sol", visibility = "list" } } }) };
            }
            if (request.RequestUri.AbsolutePath.EndsWith("/revoke")) { RevokeCalls++; return new(RevocationStatus); }
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct)).ToDictionary(p => p.Key, p => p.Value.ToString());
            Forms.Add(form);
            if (InvalidGrant) return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
            var refresh = form["grant_type"] == "refresh_token";
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                access_token = refresh ? "rotated-access" : "fixture-access", refresh_token = refresh ? "rotated-refresh" : "fixture-refresh",
                id_token = "fixture-id", token_type = "Bearer", expires_in = 3600, scope = Scope
            }) };
        }
    }
    private sealed class InferenceHandler(string outcome) : HttpMessageHandler
    {
        public JsonElement Body { get; private set; }
        public string? Bearer { get; private set; }
        public int Calls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++; Bearer = request.Headers.Authorization?.Parameter;
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)); Body = body.RootElement.Clone();
            var delta = "data: {\"type\":\"response.output_text.delta\",\"delta\":\"partial\"}\n\n";
            var terminal = outcome == "complete" ? new { status = "completed", output = new[] { new { content = new[] { new { type = "output_text", text = "{\"answer\":\"ok\"}" } } } } } : (object)new { status = "failed", error = new { code = "subscription_sharing_usage_limit_exceeded", message = "Limit reached" } };
            var stream = delta + (outcome == "interrupted" ? "" : "data: " + JsonSerializer.Serialize(new { type = outcome == "complete" ? "response.completed" : "response.failed", response = terminal }) + "\n\n");
            return new(HttpStatusCode.OK) { Content = new StringContent(stream, Encoding.UTF8, "text/event-stream") };
        }
    }
}
