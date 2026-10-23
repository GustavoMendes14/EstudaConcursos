using EstudaConcursos.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/simulations")]
public sealed class SimulationsController(SimulationService service) : AuthenticatedController
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SimulationSummary>>> List([FromQuery] Guid contestId, CancellationToken ct) =>
        Ok(await service.List(UserId, contestId, ct));
    [HttpGet("template")]
    public async Task<ActionResult<SimulationPlan?>> Template([FromQuery] Guid contestId, CancellationToken ct) =>
        Ok(await service.Template(UserId, contestId, ct));
    [HttpPost("plan/{contestId:guid}"), EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Plan(Guid contestId, CancellationToken ct) =>
        Ok(JobResponse.From(await service.Analyze(UserId, contestId, ct)));
    [HttpPost, EnableRateLimiting("ai")]
    public async Task<ActionResult<JobResponse>> Generate(CreateSimulationInput input, CancellationToken ct) =>
        Ok(JobResponse.From(await service.Generate(UserId, input, ct)));
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SimulationResponse>> Get(Guid id, CancellationToken ct) => Ok(await service.Get(UserId, id, ct));
    [HttpPost("{id:guid}/start")]
    public async Task<ActionResult<SimulationResponse>> Start(Guid id, CancellationToken ct) => Ok(await service.Start(UserId, id, ct));
    [HttpPost("{id:guid}/retake")]
    public async Task<ActionResult<SimulationResponse>> Retake(Guid id, CancellationToken ct) => Ok(await service.Retake(UserId, id, ct));
    [HttpPost("{id:guid}/finish")]
    public async Task<ActionResult<SimulationResponse>> Finish(Guid id, CancellationToken ct) => Ok(await service.Finish(UserId, id, ct));
    [HttpPost("{id:guid}/items/{itemId:guid}/answer")]
    public async Task<ActionResult<SimulationResponse>> Answer(Guid id, Guid itemId, AnswerInput input, CancellationToken ct) =>
        Ok(await service.Answer(UserId, id, itemId, input.AlternativeId, ct));
}
