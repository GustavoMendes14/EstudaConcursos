using System.Text.Json;
using EstudaConcursos.Domain;

namespace EstudaConcursos.Application;

public static class JobBatchProgress
{
    public static void Refresh(BackgroundJob parent, IReadOnlyList<BackgroundJob> children,
        JobStatus? forcedStatus = null, string? message = null)
    {
        var completed = children.Count(x => x.Status is JobStatus.Completed or JobStatus.Partial);
        var failed = children.Count(x => x.Status == JobStatus.Failed);
        var queued = children.Count(x => x.Status == JobStatus.Queued);
        var running = children.Count(x => x.Status == JobStatus.Processing);
        var paused = children.Count(x => x.Status == JobStatus.Paused);
        var cancelled = children.Count(x => x.Status == JobStatus.Cancelled);
        var processed = completed + failed + cancelled;
        parent.Status = forcedStatus ?? (queued + running > 0 ? JobStatus.Processing : paused > 0 ? JobStatus.Paused :
            cancelled == children.Count ? JobStatus.Cancelled : failed == children.Count ? JobStatus.Failed :
            failed + cancelled > 0 || children.Any(x => x.Status == JobStatus.Partial) ? JobStatus.Partial : JobStatus.Completed);
        parent.Result = JsonSerializer.Serialize(new { total = children.Count, processed, completed, failed, queued, running, paused, cancelled,
            message = message ?? $"{processed} de {children.Count} tarefas processadas; {queued} na fila, {running} em execução, {paused} pausadas, {cancelled} canceladas e {failed} com falha." });
        parent.Error = parent.Status == JobStatus.Failed ? "Nenhuma tarefa foi concluída. Consulte as falhas." : null;
        parent.UpdatedAt = DateTimeOffset.UtcNow;
    }
}
