using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
namespace EstudaConcursos.Controllers;

[Route("api/capabilities")]
public sealed class CapabilitiesController(IAiClient ai) : AuthenticatedController
{
    [HttpGet]
    public ActionResult<CapabilitiesResponse> Get() => Ok(new CapabilitiesResponse(ai.Configured, AutomaticExamImport: true));
}
