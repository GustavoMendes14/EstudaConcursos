using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Infrastructure;
using Xunit;
namespace EstudaConcursos.Tests;

public sealed class JobFailureResultTests
{
    [Fact]
    public void ProviderFailureRetainsConfirmedSearchProgressAndSourceDiagnostics()
    {
        const string progress = """
            {"imported":3,"missing":7,"sources":[{"url":"https://example.org/proof.pdf"}],
             "sourceFailures":[{"host":"example.org","code":"access_denied","httpStatus":403}],
             "nextStep":"Confira as fontes."}
            """;
        using var result = JsonDocument.Parse(JobWorker.WithProviderError(progress,
            new ProviderErrorDetails("ChatGPT", "fixture", 200, "subscription_sharing_usage_limit_exceeded", null, null, null, null)));
        Assert.Equal(3, result.RootElement.GetProperty("imported").GetInt32());
        Assert.Equal(7, result.RootElement.GetProperty("missing").GetInt32());
        Assert.Equal(403, result.RootElement.GetProperty("sourceFailures")[0].GetProperty("httpStatus").GetInt32());
        Assert.Single(result.RootElement.GetProperty("sources").EnumerateArray());
        Assert.Equal("Confira as fontes.", result.RootElement.GetProperty("nextStep").GetString());
        Assert.Equal("subscription_sharing_usage_limit_exceeded", result.RootElement.GetProperty("errorDetails").GetProperty("code").GetString());
    }
}
