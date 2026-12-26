using System.Text.Json;
using System.Text.Json.Nodes;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed class JobService(IJobRepository repository, IUnitOfWork unitOfWork, IAiClient ai)
{
    public void RequireConfigured()
    {
        if (!ai.Configured)
            throw new AppException(503, "A IA ainda não está disponível para sua conta. Conecte o ChatGPT ou configure a API na página IA e ChatGPT.");
    }
    public async Task<BackgroundJob> Enqueue(string userId, JobKind kind, object payload, CancellationToken ct, Guid? contestId = null, string? label = null)
    {
        RequireConfigured();
        if (kind != JobKind.PrepareSimulation && await repository.CountActiveAsync(userId, ct) >= 3)
            throw new AppException(429, "Aguarde a conclusão dos seus processamentos em andamento.");
        var job = new BackgroundJob { UserId = userId, ContestId = contestId, Kind = kind, Label = label, Payload = JsonSerializer.Serialize(payload) };
        repository.Add(job);
        await unitOfWork.SaveChangesAsync(ct);
        return job;
    }
    public async Task<IReadOnlyList<JobResponse>> List(string userId, CancellationToken ct) =>
        (await repository.ListAsync(userId, ct)).Select(JobResponse.From).ToArray();
    public async Task<JobResponse> Get(string userId, Guid id, CancellationToken ct)
    {
        var job = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Processamento não encontrado.");
        return JobResponse.From(job) with { Children = (await repository.ChildrenAsync(userId, id, ct)).Select(JobResponse.From).ToArray() };
    }
    public async Task<BackgroundJob> Batch(string userId, Guid contestId, JobKind kind,
        IEnumerable<(JobKind Kind, object Payload, string Label)> items, CancellationToken ct, bool automatic = false, object? payload = null)
    {
        RequireConfigured();
        if (kind != JobKind.GenerateSimulation)
        {
            var existing = await repository.FindBatchAsync(userId, contestId, kind, ct, automatic);
            if (existing is not null)
            {
                if (existing.Status == JobStatus.Paused)
                    throw new AppException(409, "Já existe uma busca pausada para este concurso. Retome ou cancele essa busca antes de iniciar outra.");
                if (kind == JobKind.ResearchContest && existing.Status is JobStatus.Queued or JobStatus.Processing && payload is SearchInput requested)
                {
                    var saved = JsonSerializer.Deserialize<SearchInput>(existing.Payload);
                    if (saved is null)
                    {
                        var child = (await repository.ChildrenAsync(userId, existing.Id, ct)).FirstOrDefault();
                        if (child is not null) saved = JsonSerializer.Deserialize<SearchInput>(child.Payload);
                    }
                    if (saved is not null && (!ExamBoardRules.Matches(saved.Board, requested.Board) || saved.Count != requested.Count))
                        throw new AppException(409, "Já existe uma busca por tema para este concurso com outra banca ou quantidade. Aguarde a conclusão antes de iniciar a nova busca.");
                }
                if (kind == JobKind.GenerateAllTopics && payload is GenerateInput generation)
                {
                    var saved = JsonSerializer.Deserialize<GenerateInput>(existing.Payload);
                    if (saved is null)
                    {
                        var child = (await repository.ChildrenAsync(userId, existing.Id, ct)).FirstOrDefault();
                        if (child is not null) saved = JsonSerializer.Deserialize<GenerateInput>(child.Payload);
                    }
                    if (saved is not null && saved.Count != generation.Count)
                        throw new AppException(409, "Já existe uma geração para este concurso com outra quantidade por tema. Aguarde sua conclusão antes de iniciar outro lote.");
                }
                return existing;
            }
        }
        if (kind != JobKind.GenerateSimulation && await repository.CountActiveAsync(userId, ct) >= 3)
            throw new AppException(429, "Aguarde os processamentos em andamento antes de iniciar outro lote.");
        var children = items.ToArray();
        if (children.Length == 0) throw new AppException(409, "O concurso ainda não possui temas para processar.");
        var parent = new BackgroundJob { UserId = userId, ContestId = contestId, Kind = kind, Status = JobStatus.Processing,
            Payload = JsonSerializer.Serialize(payload),
            Attempts = 1, Result = JsonSerializer.Serialize(new { total = children.Length, processed = 0, completed = 0, failed = 0,
                queued = children.Length, running = 0, message = "Processamento por tema na fila, aguardando um processador disponível." }) };
        repository.Add(parent);
        foreach (var item in children) repository.Add(new BackgroundJob { UserId = userId, ContestId = contestId,
            ParentJobId = parent.Id, Kind = item.Kind, Label = item.Label, Payload = JsonSerializer.Serialize(item.Payload) });
        await unitOfWork.SaveChangesAsync(ct);
        return parent;
    }
    public async Task<JobResponse> Retry(string userId, Guid id, CancellationToken ct)
    {
        RequireConfigured();
        var job = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Processamento não encontrado.");
        if (job.Status is JobStatus.Paused or JobStatus.Cancelled)
            throw new AppException(409, "Uma busca pausada deve ser retomada; uma busca cancelada não pode ser reprocessada.");
        if (job.ParentJobId.HasValue)
        {
            var owner = await repository.FindAsync(userId, job.ParentJobId.Value, ct);
            if (owner?.Status is JobStatus.Paused or JobStatus.Cancelled)
                throw new AppException(409, "O lote desta busca está pausado ou cancelado. Retome o lote pausado antes de tentar novamente.");
        }
        if (job.Kind is JobKind.GenerateAllTopics or JobKind.ResearchContest or JobKind.GenerateSimulation or JobKind.GenerateTopicGuides)
        {
            var children = await repository.ChildrenAsync(userId, id, ct);
            var retryable = children.Where(x => x.Status == JobStatus.Failed).ToArray();
            if (retryable.Length == 0)
                throw new AppException(409, "Não há tarefas com falha para tentar novamente.");
            foreach (var child in retryable)
            {
                var tracked = (await repository.FindAsync(userId, child.Id, ct))!;
                ResetForRetry(tracked);
            }
            RefreshRetriedBatch(job, children, retryable.Select(x => x.Id).ToHashSet());
            await unitOfWork.SaveChangesAsync(ct);
            return JobResponse.From(job);
        }
        if (job.Status != JobStatus.Failed)
            throw new AppException(409, "Somente tarefas com falha podem ser processadas novamente.");
        ResetForRetry(job);
        if (job.ParentJobId.HasValue)
        {
            var parent = await repository.FindAsync(userId, job.ParentJobId.Value, ct);
            if (parent is not null)
                RefreshRetriedBatch(parent, await repository.ChildrenAsync(userId, parent.Id, ct), [job.Id]);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return JobResponse.From(job);
    }
    private static void ResetForRetry(BackgroundJob job)
    {
        job.Status = JobStatus.Queued;
        job.Error = null;
        job.Result = null;
        // Preserve total attempts and the private checkpoint. Rotate the lease to fence stale/duplicate requests.
        job.LeaseId = Guid.NewGuid();
        job.UpdatedAt = DateTimeOffset.UtcNow;
    }
    private static void RefreshRetriedBatch(BackgroundJob parent, IReadOnlyList<BackgroundJob> children, HashSet<Guid> retried)
    {
        var completed = children.Count(x => !retried.Contains(x.Id) && x.Status is JobStatus.Completed or JobStatus.Partial);
        var failed = children.Count(x => !retried.Contains(x.Id) && x.Status == JobStatus.Failed);
        var queued = children.Count(x => retried.Contains(x.Id) || x.Status == JobStatus.Queued);
        var running = children.Count(x => !retried.Contains(x.Id) && x.Status == JobStatus.Processing);
        var paused = children.Count(x => x.Status == JobStatus.Paused);
        var cancelled = children.Count(x => x.Status == JobStatus.Cancelled);
        parent.Status = JobStatus.Processing;
        parent.Error = null;
        parent.LeaseId = Guid.NewGuid();
        parent.UpdatedAt = DateTimeOffset.UtcNow;
        parent.Result = JsonSerializer.Serialize(new { total = children.Count, processed = completed + failed + cancelled, completed, failed, queued, running, paused, cancelled,
            message = "Nova tentativa agendada somente para as tarefas com falha. O trabalho concluído foi preservado." });
    }

    public Task<JobResponse> Pause(string userId, Guid id, CancellationToken ct) => ControlSearch(userId, id, JobStatus.Paused, ct);
    public Task<JobResponse> Resume(string userId, Guid id, CancellationToken ct) => ControlSearch(userId, id, JobStatus.Queued, ct);
    public Task<JobResponse> Cancel(string userId, Guid id, CancellationToken ct) => ControlSearch(userId, id, JobStatus.Cancelled, ct);

    private async Task<JobResponse> ControlSearch(string userId, Guid id, JobStatus target, CancellationToken ct)
    {
        var job = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Busca não encontrada.");
        if (job.Kind is not (JobKind.SearchSources or JobKind.ResearchContest))
            throw new AppException(400, "Pausar, retomar e cancelar estão disponíveis somente para buscas de questões.");
        if (job.Status == target) return JobResponse.From(job);
        if (target == JobStatus.Queued) RequireConfigured();
        var allowed = target switch
        {
            JobStatus.Paused => job.Status is JobStatus.Queued or JobStatus.Processing,
            JobStatus.Queued => job.Status == JobStatus.Paused,
            _ => job.Status is JobStatus.Queued or JobStatus.Processing or JobStatus.Paused or JobStatus.Failed ||
                job.Kind == JobKind.ResearchContest && job.Status == JobStatus.Partial
        };
        if (!allowed) throw new AppException(409, "Esta busca não permite a ação solicitada no estado atual.");

        BackgroundJob? parent = null;
        if (job.ParentJobId.HasValue)
        {
            parent = await repository.FindAsync(userId, job.ParentJobId.Value, ct);
            if (parent?.Status == JobStatus.Cancelled || target == JobStatus.Queued && parent?.Status == JobStatus.Paused)
                throw new AppException(409, "O lote está pausado ou cancelado. Use Retomar busca no lote pausado.");
        }
        if (target == JobStatus.Queued && (parent is null || parent.Status == JobStatus.Paused) &&
            await repository.CountActiveAsync(userId, ct) >= 3)
            throw new AppException(429, "Aguarde os processamentos em andamento antes de retomar outra busca.");

        var message = target == JobStatus.Paused ? "Busca pausada. O progresso salvo será mantido para retomar."
            : target == JobStatus.Cancelled ? "Busca cancelada. Questões e fontes já salvas foram preservadas."
            : "Busca retomada e devolvida à fila a partir do progresso salvo.";
        if (job.Kind == JobKind.ResearchContest)
        {
            var children = await repository.ChildrenForUpdateAsync(userId, job.Id, ct);
            var selected = children.Where(x => target == JobStatus.Paused ? x.Status is JobStatus.Queued or JobStatus.Processing :
                target == JobStatus.Queued ? x.Status == JobStatus.Paused :
                x.Status is JobStatus.Queued or JobStatus.Processing or JobStatus.Paused or JobStatus.Failed).ToArray();
            if (selected.Length == 0) throw new AppException(409, "Não há partes desta busca disponíveis para a ação solicitada.");
            foreach (var child in selected) ChangeSearchState(child, target, message);
            job.LeaseId = Guid.NewGuid();
            JobBatchProgress.Refresh(job, children, target == JobStatus.Queued ? null : target, message);
        }
        else
        {
            ChangeSearchState(job, target, message);
            if (parent is not null)
            {
                var siblings = await repository.ChildrenForUpdateAsync(userId, parent.Id, ct);
                parent.LeaseId = Guid.NewGuid();
                JobBatchProgress.Refresh(parent, siblings);
            }
        }
        await unitOfWork.SaveChangesAsync(ct);
        return JobResponse.From(job);
    }

    private static void ChangeSearchState(BackgroundJob job, JobStatus status, string message)
    {
        job.Status = status;
        job.LeaseId = Guid.NewGuid();
        job.UpdatedAt = DateTimeOffset.UtcNow;
        job.Error = null;
        var result = job.Result is null ? new JsonObject() : JsonNode.Parse(job.Result)!.AsObject();
        result["message"] = message;
        job.Result = result.ToJsonString();
    }
}
