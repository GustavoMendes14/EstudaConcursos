using EstudaConcursos.Application;
using Microsoft.AspNetCore.Mvc;
namespace EstudaConcursos.Controllers;

[Route("api/topics")]
public sealed class TopicsController(TopicService service) : AuthenticatedController
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TopicResponse>>> List(CancellationToken ct, [FromQuery] Guid? contestId = null) =>
        Ok(await service.List(UserId, ct, contestId));
    [HttpPost]
    public async Task<ActionResult<TopicDetailsResponse>> Create([FromBody] TopicInput input, CancellationToken ct)
    {
        var topic = await service.Create(UserId, input, ct);
        return Ok(new TopicDetailsResponse(topic.Id, topic.Name, topic.ParentId, topic.ContestId));
    }
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TopicDetailsResponse>> Update(Guid id, [FromBody] TopicInput input, CancellationToken ct)
    {
        var topic = await service.Update(UserId, id, input, ct);
        return Ok(new TopicDetailsResponse(topic.Id, topic.Name, topic.ParentId, topic.ContestId));
    }
}
