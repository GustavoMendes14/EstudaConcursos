using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace EstudaConcursos.Tests;

public sealed class ControllerRoutesTests
{
    [Fact]
    public void ExistingApiRoutesAreHandledByControllersAndKeepAuthorization()
    {
        using var app = new ApiTestApplication();
        using var client = app.CreateClient();
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("api/", StringComparison.Ordinal) == true).ToArray();
        var actual = endpoints.SelectMany(endpoint => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
            .Select(method => $"{method} /{endpoint.RoutePattern.RawText!.TrimEnd('/')}")).ToHashSet();
        string[] expected = [
            "GET /api/auth/csrf", "POST /api/auth/register", "POST /api/auth/login", "GET /api/auth/me", "POST /api/auth/logout",
            "GET /api/capabilities", "GET /api/topics", "POST /api/topics", "PUT /api/topics/{id:guid}",
            "GET /api/questions", "GET /api/questions/summary", "GET /api/questions/{id:guid}", "PUT /api/questions/{id:guid}",
            "POST /api/questions/{id:guid}/availability", "DELETE /api/questions/{id:guid}",
            "POST /api/questions/import", "POST /api/questions/import-pdf", "POST /api/questions/generate", "POST /api/questions/research",
            "POST /api/questions/{id:guid}/reports", "GET /api/study/summary", "POST /api/study/sessions", "GET /api/study/sessions/{id:guid}",
            "POST /api/study/sessions/{sessionId:guid}/items/{itemId:guid}/answer",
            "POST /api/study/sessions/{sessionId:guid}/items/{itemId:guid}/explanation",
            "GET /api/dashboard", "GET /api/history", "GET /api/reporting/performance", "GET /api/jobs", "GET /api/jobs/{id:guid}",
            "POST /api/jobs/{id:guid}/retry", "POST /api/jobs/{id:guid}/pause", "POST /api/jobs/{id:guid}/resume",
            "POST /api/jobs/{id:guid}/cancel", "GET /api/notices", "POST /api/notices",
            "GET /api/notices/{id:guid}/file", "GET /api/health/live", "GET /api/health/ready",
            "GET /api/notices/{id:guid}/sources", "PUT /api/notices/{id:guid}/settings", "POST /api/notices/{id:guid}/research",
            "GET /api/chatgpt", "POST /api/chatgpt/connect", "GET /api/chatgpt/callback",
            "POST /api/chatgpt/preferences", "POST /api/chatgpt/models", "POST /api/chatgpt/disconnect",
            "GET /api/simulations", "GET /api/simulations/template", "POST /api/simulations", "POST /api/simulations/plan/{contestId:guid}",
            "GET /api/simulations/{id:guid}", "POST /api/simulations/{id:guid}/start", "POST /api/simulations/{id:guid}/finish",
            "POST /api/simulations/{id:guid}/items/{itemId:guid}/answer", "POST /api/simulations/{id:guid}/retake",
            "GET /api/topic-guides", "POST /api/topic-guides", "POST /api/topic-guides/batch",
            "GET /api/calendar", "PUT /api/calendar/{id:guid}", "POST /api/calendar/{id:guid}/extract"
        ];
        Assert.Equal(expected.Order(), actual.Order());
        foreach (var endpoint in endpoints)
        {
            Assert.NotNull(endpoint.Metadata.GetMetadata<ControllerActionDescriptor>());
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
                Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
        }
    }
}
