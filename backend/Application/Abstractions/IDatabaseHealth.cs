namespace EstudaConcursos.Application.Abstractions;

public interface IDatabaseHealth
{
    Task<HealthResponse> CheckAsync(CancellationToken ct);
}
