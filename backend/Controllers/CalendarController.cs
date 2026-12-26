using EstudaConcursos.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/calendar")]
public sealed class CalendarController(CalendarService calendar) : AuthenticatedController
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CalendarContestResponse>>> List(CancellationToken ct) => Ok(await calendar.List(UserId, ct));
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<CalendarContestResponse>> Update(Guid id, CalendarUpdateInput input, CancellationToken ct) =>
        Ok(await calendar.Update(UserId, id, input, ct));
    [HttpPost("{id:guid}/extract")]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Extract(Guid id, CancellationToken ct)
    {
        var job = await calendar.RequestExtraction(UserId, id, ct);
        return Accepted($"/api/jobs/{job.Id}", JobResponse.From(job));
    }
}
