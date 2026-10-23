using EstudaConcursos.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/topic-guides")]
public sealed class TopicGuidesController(TopicGuideService service) : AuthenticatedController
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TopicGuideResponse>>> List([FromQuery] Guid? contestId, CancellationToken ct) =>
        Ok(await service.List(UserId, contestId, ct));
    [HttpPost, EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Generate(TopicGuideInput input, CancellationToken ct) =>
        Ok(JobResponse.From(await service.Request(UserId, input, ct)));
    [HttpPost("batch"), EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> GenerateAll(TopicGuideBatchInput input, CancellationToken ct) =>
        Ok(JobResponse.From(await service.RequestAll(UserId, input, ct)));
}
