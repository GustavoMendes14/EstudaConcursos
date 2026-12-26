using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class OpenAiClientTests
{
    [Fact]
    public async Task ResponsesInputUsesCompactUnicodeTextWithoutChangingPropertyNames()
    {
        using var handler = new ResponseHandler();
        using var http = new HttpClient(handler);
        var client = new OpenAiClient(http, Options.Create(new AiOptions { ApiKey = "synthetic-test-key", Model = "fixture" }));
        await client.Structured<Dictionary<string, string>>("Fixture", new { SelectedRole = "Guarda Municipal", Topic = "Questão de legislação" },
            AiSchema.Object(("answer", AiSchema.Text)), default);
        var input = handler.Body.GetProperty("input").GetString()!;
        Assert.Contains("Questão de legislação", input); Assert.Contains("SelectedRole", input);
        Assert.DoesNotContain("\\u00", input);
    }
    [Theory]
    [InlineData(null, "high", false)]
    [InlineData("low", "low", false)]
    [InlineData("high", "high", true)]
    public async Task ResponsesRequestUsesConfiguredReasoningEffort(string? configuredEffort, string expectedEffort, bool search)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Ai:ApiKey"] = "synthetic-test-key",
            ["Ai:Model"] = "gpt-6.1-sol",
            ["Ai:AllowedSourceDomains:0"] = "example.invalid"
        };
        if (configuredEffort is not null) settings["Ai:ReasoningEffort"] = configuredEffort;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var options = configuration.GetSection("Ai").Get<AiOptions>()!;
        using var handler = new ResponseHandler();
        using var http = new HttpClient(handler);
        var client = new OpenAiClient(http, Options.Create(options));
        var result = await client.Structured<Dictionary<string, string>>("Fixture de teste.", new { topic = "Fixture" },
            new { type = "object", properties = new { answer = new { type = "string" } }, required = new[] { "answer" }, additionalProperties = false },
            default, search);

        Assert.Equal("ok", result["answer"]);
        Assert.Equal("https://api.openai.com/v1/responses", handler.RequestUri?.AbsoluteUri);
        Assert.Equal("gpt-6.1-sol", handler.Body.GetProperty("model").GetString());
        Assert.Equal(expectedEffort, handler.Body.GetProperty("reasoning").GetProperty("effort").GetString());
        Assert.False(handler.Body.GetProperty("store").GetBoolean());
        Assert.Equal(search, handler.Body.TryGetProperty("tools", out var tools));
        if (search)
            Assert.Equal("web_search", tools[0].GetProperty("type").GetString());
    }

    [Theory]
    [InlineData(429, "credit_balance_exhausted", "insufficient_quota", "créditos")]
    [InlineData(429, "rate_limit_exceeded", "rate_limit_error", "limite de requisições")]
    [InlineData(401, "invalid_api_key", "invalid_request_error", "chave")]
    [InlineData(403, null, "permission_error", "permissão")]
    [InlineData(404, "model_not_found", "invalid_request_error", "modelo")]
    [InlineData(400, "invalid_json_schema", "invalid_request_error", "formato")]
    [InlineData(400, "context_length_exceeded", "invalid_request_error", "contexto")]
    [InlineData(503, "server_error", "server_error", "indisponível")]
    public async Task ProviderFailuresExposeUsefulDiagnosticsWithoutLeakingSecrets(int status, string? code, string type, string expectedSummary)
    {
        const string key = "sk-fixture-secret";
        using var handler = new FailureHandler((HttpStatusCode)status, JsonSerializer.Serialize(new { error = new
        {
            code, type, param = "text.format.schema", message = $"Provider diagnostic: {key}; sk-proj-masked***; Bearer private.token; Password=db-secret"
        } }));
        using var http = new HttpClient(handler);
        var logger = new CapturingLogger();
        var client = new OpenAiClient(http, Options.Create(new AiOptions { ApiKey = key, Model = "gpt-6.1-sol" }), logger);
        var error = await Assert.ThrowsAsync<AppException>(() => client.Structured<object>("fixture", new { document = "PRIVATE_DOCUMENT" }, new { }, default));
        Assert.Equal(502, error.Status);
        Assert.Contains(expectedSummary, error.Message, StringComparison.OrdinalIgnoreCase);
        var details = Assert.IsType<ProviderErrorDetails>(error.ProviderError);
        Assert.Equal(status, details.HttpStatus);
        Assert.Equal(code, details.Code);
        Assert.Equal(type, details.Type);
        Assert.Equal("text.format.schema", details.Parameter);
        Assert.Equal("req_fixture", details.RequestId);
        Assert.Contains("Provider diagnostic", details.Message);
        var visible = JsonSerializer.Serialize(details);
        foreach (var secret in new[] { key, "sk-proj-masked", "private.token", "db-secret", "PRIVATE_DOCUMENT" })
        {
            Assert.DoesNotContain(secret, visible);
            Assert.DoesNotContain(secret, string.Join(" ", logger.Messages));
        }
        Assert.DoesNotContain("Provider diagnostic", string.Join(" ", logger.Messages));
        Assert.Contains("req_fixture", string.Join(" ", logger.Messages));
    }

    [Fact]
    public async Task HtmlErrorBodiesAreNotExposed()
    {
        using var handler = new FailureHandler(HttpStatusCode.BadGateway, "<html>PRIVATE_PROXY_CONTENT</html>");
        using var http = new HttpClient(handler);
        var client = new OpenAiClient(http, Options.Create(new AiOptions { ApiKey = "fixture", Model = "gpt-6.1-sol" }));
        var error = await Assert.ThrowsAsync<AppException>(() => client.Structured<object>("fixture", new { }, new { }, default));
        Assert.Null(error.ProviderError!.Message);
        Assert.Equal(502, error.ProviderError.HttpStatus);
        Assert.DoesNotContain("PRIVATE_PROXY_CONTENT", JsonSerializer.Serialize(error.ProviderError));
    }

    [Fact]
    public async Task IncompleteResponsesExplainTokenLimit()
    {
        using var handler = new FailureHandler(HttpStatusCode.OK, "{\"status\":\"incomplete\",\"incomplete_details\":{\"reason\":\"max_output_tokens\"},\"output\":[]}");
        using var http = new HttpClient(handler);
        var client = new OpenAiClient(http, Options.Create(new AiOptions { ApiKey = "fixture", Model = "gpt-6.1-sol" }));
        var error = await Assert.ThrowsAsync<AppException>(() => client.Structured<object>("fixture", new { }, new { }, default));
        Assert.Contains("limite de tokens", error.Message);
        Assert.Equal("max_output_tokens", error.ProviderError!.Code);
    }

    [Theory]
    [InlineData(true, "timeout", 504)]
    [InlineData(false, "connection_error", 503)]
    public async Task TransportFailuresHaveSafeActionableMessages(bool timeout, string code, int status)
    {
        using var handler = new FailureHandler(HttpStatusCode.OK, "", timeout ? new TaskCanceledException("PRIVATE_TRANSPORT") : new HttpRequestException("PRIVATE_TRANSPORT"));
        using var http = new HttpClient(handler);
        var client = new OpenAiClient(http, Options.Create(new AiOptions { ApiKey = "fixture", Model = "gpt-6.1-sol" }));
        var error = await Assert.ThrowsAsync<AppException>(() => client.Structured<object>("fixture", new { }, new { }, default));
        Assert.Equal(status, error.Status);
        Assert.Equal(code, error.ProviderError!.Code);
        Assert.Null(error.ProviderError.HttpStatus);
        Assert.DoesNotContain("PRIVATE_TRANSPORT", error.Message);
    }

    private sealed class FailureHandler(HttpStatusCode status, string content, Exception? failure = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (failure is not null) return Task.FromException<HttpResponseMessage>(failure);
            var response = new HttpResponseMessage(status) { Content = new StringContent(content) };
            response.Headers.Add("x-request-id", "req_fixture");
            return Task.FromResult(response);
        }
    }

    private sealed class CapturingLogger : ILogger<OpenAiClient>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private sealed class ResponseHandler : HttpMessageHandler
    {
        public JsonElement Body { get; private set; }
        public Uri? RequestUri { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Body = json.RootElement.Clone();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    status = "completed",
                    output = new[] { new { content = new[] { new { type = "output_text", text = "{\"answer\":\"ok\"}" } } } }
                })
            };
        }
    }
}
