using EstudaConcursos.Application;
using EstudaConcursos.Domain;
using Microsoft.AspNetCore.Mvc;
namespace EstudaConcursos.Controllers;

[Route("api")]
public sealed class ReportingController(ReportingService reporting) : AuthenticatedController
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<DashboardResponse>> Dashboard(CancellationToken ct, [FromQuery] Guid? contestId = null) =>
        Ok(await reporting.Dashboard(UserId, ct, contestId));
    [HttpGet("history")]
    public async Task<ActionResult<PageResponse<SessionSummary>>> History([FromQuery] int? page, CancellationToken ct, [FromQuery] Guid? contestId = null) =>
        Ok(await reporting.History(UserId, page, ct, contestId));
    [HttpGet("reporting/performance")]
    public async Task<ActionResult<PerformanceReportResponse>> Performance(
        [FromQuery] Guid? contestId, [FromQuery] string? period, [FromQuery] QuestionOrigin? origin,
        [FromQuery] int? tzOffsetMinutes, CancellationToken ct) =>
        Ok(await reporting.Performance(UserId, period, origin, tzOffsetMinutes, ct, contestId));
}
