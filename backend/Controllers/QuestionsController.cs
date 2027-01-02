using EstudaConcursos.Application;
using EstudaConcursos.Controllers.Requests;
using EstudaConcursos.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/questions")]
public sealed class QuestionsController(QuestionService questions, AiWorkflows ai, ExamPdfImportService examPdfImport) : AuthenticatedController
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
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<QuestionDetailResponse>> Get(Guid id, CancellationToken ct) =>
        Ok(await questions.Get(UserId, id, ct));
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<QuestionDetailResponse>> Update(Guid id, [FromBody] UpdateQuestionInput input, CancellationToken ct) =>
        Ok(await questions.Update(UserId, id, input, ct));
    [HttpPost("{id:guid}/availability")]
    public async Task<ActionResult<QuestionSummary>> SetAvailability(Guid id, [FromBody] SetQuestionAvailabilityInput input, CancellationToken ct) =>
        Ok(await questions.SetAvailability(UserId, id, input, ct));
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await questions.Delete(UserId, id, ct);
        return NoContent();
    }
    [HttpPost("import")]
    public async Task<ActionResult<IdResponse>> Import([FromBody] ImportQuestionInput input, CancellationToken ct) =>
        Ok(new IdResponse((await questions.Import(UserId, input, ct)).Id));
    [HttpPost("import-pdf")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(32 * 1024 * 1024)]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> ImportPdf([FromForm] ImportExamPdfRequest input, CancellationToken ct)
    {
        await using var examStream = input.ExamFile.OpenReadStream();
        await using var answerStream = input.AnswerKeyFile?.OpenReadStream();
        var job = await examPdfImport.Enqueue(UserId, new ExamPdfImportInput(
            input.ContestId,
            input.TopicId,
            input.Board,
            input.Exam,
            input.Role,
            input.Year,
            input.SourceUrl,
            input.OfficialAnswerConfirmed,
            new ExamPdfFileUpload(input.ExamFile.FileName, input.ExamFile.Length, examStream),
            input.AnswerKeyFile is not null && answerStream is not null
                ? new ExamPdfFileUpload(input.AnswerKeyFile.FileName, input.AnswerKeyFile.Length, answerStream)
                : null), ct);
        return Accepted($"/api/jobs/{job.Id}", job);
    }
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
