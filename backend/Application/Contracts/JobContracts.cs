using System.Text.Json.Nodes;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed record JobResponse(Guid Id, JobKind Kind, JobStatus Status, string? Error, int Attempts,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, JsonNode? Result, Guid? ContestId = null,
    Guid? ParentJobId = null, string? Label = null, IReadOnlyList<JobResponse>? Children = null)
{
    public static JobResponse From(BackgroundJob job) => new(job.Id, job.Kind, job.Status, job.Error,
        job.Attempts, job.CreatedAt, job.UpdatedAt,
        job.Kind == JobKind.GenerateTopicGuide && job.Result is not null && JsonNode.Parse(job.Result)?["guide"] is not null
            ? new JsonObject { ["message"] = JsonNode.Parse(job.Result)?["message"]?.GetValue<string>() }
            : job.Kind == JobKind.GenerateSimulationPart && job.Result is not null && JsonNode.Parse(job.Result)?["questions"] is not null
            ? JsonNode.Parse("{\"message\":\"Parte gerada e revisada. Gabarito disponível somente ao finalizar o simulado.\"}")
            : job.Result is null ? null : JsonNode.Parse(job.Result), job.ContestId, job.ParentJobId, job.Label);
}
public sealed record HealthResponse(string Status);
public sealed record CapabilitiesResponse(bool Ai, bool Ocr = false, bool AutomaticExamImport = false);
