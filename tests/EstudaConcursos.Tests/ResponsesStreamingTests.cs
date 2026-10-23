using System.Net;
using System.Text;
using System.Text.Json;
using EstudaConcursos.Application;
using EstudaConcursos.Infrastructure;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class ResponsesStreamingTests
{
    private static string Event(object value) => "data: " + JsonSerializer.Serialize(value) + "\n\n";
    private static string Delta(string text, int output = 1, int content = 0) =>
        Event(new { type = "response.output_text.delta", output_index = output, content_index = content, delta = text });
    private static string Terminal(string status = "completed") =>
        Event(new { type = "response." + status, response = new { status, output = Array.Empty<object>() } });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReassemblesTextDeltasWhenCompletedSnapshotHasNoText(bool finalNewline)
    {
        var stream = ": keep-alive\n\n" + Event(new { type = "response.output_item.added", output_index = 0, item = new { type = "reasoning" } }) +
            Delta("{\"answer\":") + Delta("\"ok\"}") + Terminal();
        Assert.Equal("ok", (await Send(finalNewline ? stream : stream.TrimEnd()))["answer"]);
    }

    [Theory]
    [InlineData("response.output_text.done")]
    [InlineData("response.content_part.done")]
    [InlineData("response.output_item.done")]
    public async Task AcceptsAuthoritativeTextSnapshotsWithoutDeltas(string type)
    {
        var part = new { type = "output_text", text = "{\"answer\":\"ok\"}" };
        var snapshot = type switch
        {
            "response.output_text.done" => Event(new { type, output_index = 0, content_index = 0, part.text }),
            "response.content_part.done" => Event(new { type, output_index = 0, content_index = 0, part }),
            _ => Event(new { type, output_index = 0, item = new { type = "message", role = "assistant", content = new[] { part } } })
        };
        Assert.Equal("ok", (await Send(snapshot + Terminal()))["answer"]);
    }

    [Fact]
    public async Task FinalSnapshotTakesPrecedenceAndDoesNotDuplicateDeltasOrDoneEvents()
    {
        var stream = Delta("{\"answer\":\"stale\"}", 0) +
            Event(new { type = "response.output_text.done", output_index = 0, content_index = 0, text = "{\"answer\":\"ok\"}" }) +
            Event(new { type = "response.completed", response = new { status = "completed", output = new[] {
                new { type = "message", content = new[] { new { type = "output_text", text = "{\"answer\":\"final\"}" } } }
            } } });
        Assert.Equal("final", (await Send(stream))["answer"]);
    }

    [Fact]
    public async Task TextPartsAreJoinedInIndexOrderAndReasoningTextIsIgnored()
    {
        var stream = Event(new { type = "response.reasoning_text.delta", output_index = 0, content_index = 0, delta = "PRIVATE_REASONING" }) +
            Delta("\"ok\"}", content: 1) + Delta("{\"answer\":") + Terminal();
        Assert.Equal("ok", (await Send(stream))["answer"]);
    }

    [Theory]
    [InlineData("interrupted", "stream_interrupted")]
    [InlineData("incomplete", "incomplete_response")]
    [InlineData("failed", "subscription_sharing_usage_limit_exceeded")]
    [InlineData("refusal", "refusal")]
    [InlineData("empty", "empty_response")]
    [InlineData("malformed", "invalid_response")]
    public async Task PartialDataAndNonTextResponsesDoNotBecomeSuccessfulAnalyses(string outcome, string expected)
    {
        var delta = Delta("{\"answer\":\"ok\"}");
        var stream = outcome switch
        {
            "interrupted" => delta + "data: [DONE]\n\n",
            "incomplete" => delta + Terminal("incomplete"),
            "failed" => delta + Event(new { type = "response.failed", response = new { status = "failed", error = new { code = expected } } }),
            "refusal" => Event(new { type = "response.refusal.delta", output_index = 0, content_index = 0, delta = "PRIVATE_REFUSAL" }) + Terminal(),
            "malformed" => Delta("invalid-json") + Terminal(),
            _ => Event(new { type = "response.output_item.done", output_index = 0, item = new { type = "reasoning" } }) + Terminal()
        };
        var error = await Assert.ThrowsAsync<AppException>(() => Send(stream));
        Assert.Equal(expected, error.ProviderError!.Code);
        Assert.DoesNotContain("PRIVATE_", JsonSerializer.Serialize(error.ProviderError));
    }

    private static async Task<Dictionary<string, string>> Send(string stream)
    {
        using var fixture = new ChatGptTests.Fixture();
        fixture.Seed("alice");
        using var handler = new StreamHandler(stream);
        using var http = new HttpClient(handler);
        var context = new AiUserContext(new HttpContextAccessor()) { BackgroundUserId = "alice" };
        var client = new OpenAiClient(http, fixture.Options, access: new AiRequestAccess(context, fixture.Connection, fixture.Options));
        return await client.Structured<Dictionary<string, string>>("fixture", new { }, new { }, default);
    }

    private sealed class StreamHandler(string stream) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(stream, Encoding.UTF8, "text/event-stream") });
    }
}
