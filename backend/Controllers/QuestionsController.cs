using EstudaConcursos.Application;
using EstudaConcursos.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/questions")]
public sealed class QuestionsController(QuestionService questions, AiWorkflows ai) : AuthenticatedController
{
    [HttpGet]
    public async Task<ActionResult<PageResponse<QuestionSummary>>> List(
        [FromQuery] int? page, CancellationToken ct, [FromQuery] Guid? contestId = null,
        [FromQuery] string? q = null, [FromQuery] Guid? topicId = null, [FromQuery] QuestionOrigin? origin = null,
        [FromQuery] string? board = null, [FromQuery] string? status = null) =>
        Ok(await questions.List(UserId, new(page, contestId, q, topicId, origin, board, status), ct));
    [HttpGet("summary")]
    public async Task<ActionResult<QuestionBankSummaryResponse>> Summary(CancellationToken ct, [FromQuery] Guid? contestId = null) =>
        Ok(await questions.Summary(UserId, contestId, ct));
    [HttpPost("import")]
    public async Task<ActionResult<IdResponse>> Import([FromBody] ImportQuestionInput input, CancellationToken ct) =>
        Ok(new IdResponse((await questions.Import(UserId, input, ct)).Id));
    [HttpPost("generate")]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Generate([FromBody] GenerateInput input, CancellationToken ct)
    {
        var job = await ai.RequestGeneration(UserId, input, ct);
        return Accepted($"/api/jobs/{job.Id}", JobResponse.From(job));
    }
    [HttpPost("research")]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Research([FromBody] SearchInput input, CancellationToken ct)
    {
        var job = await ai.RequestSearch(UserId, input, ct);
        return Accepted($"/api/jobs/{job.Id}", JobResponse.From(job));
    }
    [HttpPost("{id:guid}/reports")]
    public async Task<IActionResult> Report(Guid id, [FromBody] ReportInput input, CancellationToken ct)
    {
        await questions.Report(UserId, id, input, ct);
        return NoContent();
    }
}
