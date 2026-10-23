using EstudaConcursos.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EstudaConcursos.Controllers;

[Route("api/chatgpt")]
public sealed class ChatGptController(ChatGptService service) : AuthenticatedController
{
    [HttpGet]
    public ActionResult<ChatGptStatus> Status() => Ok(service.Status(UserId));

    [HttpPost("connect")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<ChatGptConnectResponse>> Connect(ChatGptConnectInput input, CancellationToken ct) =>
        Ok(await service.Connect(UserId, input, ct));

    // O retorno usa 127.0.0.1, sem o cookie de localhost. O state de uso único identifica a tentativa e seu proprietário.
    [AllowAnonymous]
    [HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string? state, [FromQuery] string? code,
        [FromQuery(Name = "client_id")] string? clientId, [FromQuery] string? error, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        var success = await service.Complete(new(state, code, clientId, error), ct);
        return Redirect("http://localhost:4200/ia?connection=" + (success ? "success" : "error"));
    }

    [HttpPost("preferences")]
    public async Task<ActionResult<ChatGptStatus>> Preferences(ChatGptPreferenceInput input, CancellationToken ct) =>
        Ok(await service.Preferences(UserId, input, ct));

    [HttpPost("models")]
    public async Task<ActionResult<ChatGptStatus>> Models(ChatGptProfileInput input, CancellationToken ct) =>
        Ok(await service.RefreshModels(UserId, input, ct));

    [HttpPost("disconnect")]
    public async Task<ActionResult<ChatGptDisconnectResponse>> Disconnect(ChatGptProfileInput input, CancellationToken ct) =>
        Ok(await service.Disconnect(UserId, input, ct));
}
