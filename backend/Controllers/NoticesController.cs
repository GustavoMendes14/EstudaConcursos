using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Controllers.Requests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/notices")]
public sealed class NoticesController(NoticeService notices, AiWorkflows ai) : AuthenticatedController
{
    [HttpGet("{id:guid}/sources")]
    public async Task<ActionResult<IReadOnlyList<ExamSourceResponse>>> Sources(Guid id, CancellationToken ct) =>
        Ok(await notices.Sources(UserId, id, ct));
    [HttpPut("{id:guid}/settings")]
    public async Task<IActionResult> Settings(Guid id, ContestSettingsInput input, CancellationToken ct)
    {
        await notices.Settings(UserId, id, input, ct); return NoContent();
    }
    [HttpPost("{id:guid}/research")]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Research(Guid id, CancellationToken ct)
    {
        var job = await ai.RequestContestSearch(UserId, id, ct);
        return Accepted($"/api/jobs/{job.Id}", JobResponse.From(job));
    }
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<NoticeResponse>>> List(CancellationToken ct) =>
        Ok(await notices.List(UserId, ct));
    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var file = await notices.Download(UserId, id, ct);
        return File(file.Content, "application/pdf", file.FileName);
    }
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(16 * 1024 * 1024)]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Upload([FromForm] NoticeUploadRequest input, CancellationToken ct)
    {
        await using var content = input.File.OpenReadStream();
        var job = await notices.Upload(UserId, input.File.FileName, input.File.Length, content, input.Role ?? "", ct,
            input.ResearchAfterAnalysis, input.SourceDomains ?? "", input.Title);
        return Accepted($"/api/jobs/{job.Id}", job);
    }
}
