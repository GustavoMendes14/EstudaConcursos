using EstudaConcursos.Application;
using EstudaConcursos.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/study")]
public sealed class StudyController(StudyService studies, AiWorkflows ai) : AuthenticatedController
{
    [HttpGet("summary")]
    public async Task<ActionResult<StudyModeSummaryResponse>> Summary(
        [FromQuery] Guid? contestId, [FromQuery] QuestionOrigin? origin, [FromQuery] Guid[]? topicIds, CancellationToken ct) =>
        Ok(await studies.Summary(UserId, topicIds, origin, ct, contestId));
    [HttpPost("sessions")]
    public async Task<ActionResult<StudySessionResponse>> Start([FromBody] StartSessionInput input, CancellationToken ct) =>
        Ok(StudyService.View(await studies.Start(UserId, input, ct)));
    [HttpGet("sessions/{id:guid}")]
    public async Task<ActionResult<StudySessionResponse>> Get(Guid id, CancellationToken ct) =>
        Ok(StudyService.View(await studies.Get(UserId, id, ct)));
    [HttpPost("sessions/{sessionId:guid}/items/{itemId:guid}/answer")]
    public async Task<ActionResult<StudyItemResponse>> Answer(Guid sessionId, Guid itemId,
        [FromBody] AnswerInput input, CancellationToken ct) =>
        Ok(StudyService.ItemView(await studies.Answer(UserId, sessionId, itemId, input.AlternativeId, ct)));
    [HttpPost("sessions/{sessionId:guid}/items/{itemId:guid}/explanation")]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<ExplanationResponse>> Explain(Guid sessionId, Guid itemId, CancellationToken ct,
        [FromQuery] bool regenerate = false) =>
        Ok(new ExplanationResponse(await ai.Explain(UserId, sessionId, itemId, ct, regenerate)));
}
