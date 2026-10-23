using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace EstudaConcursos.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/health")]
public sealed class HealthController(IDatabaseHealth health) : ControllerBase
{
    [HttpGet("live")]
    public ActionResult<HealthResponse> Live() => Ok(new HealthResponse("ok"));
    [HttpGet("ready")]
    public async Task<ActionResult<HealthResponse>> Ready(CancellationToken ct)
    {
        var result = await health.CheckAsync(ct);
        return StatusCode(result.Status == "ok" ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable, result);
    }
}
