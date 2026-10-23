using EstudaConcursos.Application;
using Microsoft.AspNetCore.Mvc;
namespace EstudaConcursos.Controllers;

[Route("api/jobs")]
public sealed class JobsController(JobService jobs) : AuthenticatedController
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<JobResponse>>> List(CancellationToken ct) =>
        Ok(await jobs.List(UserId, ct));
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<JobResponse>> Get(Guid id, CancellationToken ct) =>
        Ok(await jobs.Get(UserId, id, ct));
    [HttpPost("{id:guid}/retry")]
    public async Task<ActionResult<JobResponse>> Retry(Guid id, CancellationToken ct) =>
        Ok(await jobs.Retry(UserId, id, ct));
    [HttpPost("{id:guid}/pause")]
    public async Task<ActionResult<JobResponse>> Pause(Guid id, CancellationToken ct) => Ok(await jobs.Pause(UserId, id, ct));
    [HttpPost("{id:guid}/resume")]
    public async Task<ActionResult<JobResponse>> Resume(Guid id, CancellationToken ct) => Ok(await jobs.Resume(UserId, id, ct));
    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<JobResponse>> Cancel(Guid id, CancellationToken ct) => Ok(await jobs.Cancel(UserId, id, ct));
}
