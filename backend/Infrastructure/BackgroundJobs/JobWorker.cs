using EstudaConcursos.Application;
using EstudaConcursos.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EstudaConcursos.Infrastructure;

public sealed class JobWorkerOptions
{
    public int Concurrency { get; set; } = 2;
}

public sealed class JobWorker(IServiceScopeFactory scopes, ILogger<JobWorker> logger, IOptions<JobWorkerOptions> options) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        Enumerable.Range(0, options.Value.Concurrency).Select(_ => Run(stoppingToken)));

    public static async Task<bool> TryClaim(StudyDbContext db, Guid id, Guid lease, CancellationToken ct) =>
        await db.Jobs.Where(x => x.Id == id && x.Status == JobStatus.Queued &&
            x.Kind != JobKind.GenerateAllTopics && x.Kind != JobKind.ResearchContest && x.Kind != JobKind.GenerateSimulation && x.Kind != JobKind.GenerateTopicGuides)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Processing).SetProperty(x => x.LeaseId, lease)
                .SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow).SetProperty(x => x.Attempts, x => x.Attempts + 1), ct) > 0;

    public static Task<List<Guid>> CandidateIds(StudyDbContext db, CancellationToken ct)
    {
        var tasks = db.Jobs.AsNoTracking().Where(x => x.Kind != JobKind.GenerateAllTopics &&
            x.Kind != JobKind.ResearchContest && x.Kind != JobKind.GenerateSimulation && x.Kind != JobKind.GenerateTopicGuides);
        // Share slots between batches; with one worker, alternate by each batch's latest activity.
        return tasks.Where(x => x.Status == JobStatus.Queued)
            .OrderBy(x => tasks.Count(active => active.Status == JobStatus.Processing &&
                (active.ParentJobId ?? active.Id) == (x.ParentJobId ?? x.Id)))
            .ThenBy(x => tasks.Where(previous => previous.Attempts > 0 &&
                (previous.ParentJobId ?? previous.Id) == (x.ParentJobId ?? x.Id))
                .Max(previous => (DateTimeOffset?)previous.UpdatedAt) ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.CreatedAt).ThenBy(x => x.Id).Select(x => x.Id).Take(8).ToListAsync(ct);
    }

    public static async Task<bool> RequeueInterrupted(StudyDbContext db, Guid id, Guid lease, CancellationToken ct) =>
        await db.Jobs.Where(x => x.Id == id && x.LeaseId == lease && x.Status == JobStatus.Processing &&
            x.Kind != JobKind.GenerateAllTopics && x.Kind != JobKind.ResearchContest && x.Kind != JobKind.GenerateSimulation && x.Kind != JobKind.GenerateTopicGuides)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Queued).SetProperty(x => x.LeaseId, (Guid?)null)
                .SetProperty(x => x.Error, (string?)null).SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), ct) > 0;

    public static bool BlocksBatch(AppException error) => error.ProviderError?.HttpStatus is 401 or 403 or 429 ||
        error.ProviderError?.Type == "insufficient_quota" ||
        error.ProviderError?.Code is "invalid_json_schema" or "model_not_found" or "subscription_sharing_unsupported_capability" or
            "subscription_sharing_usage_limit_exceeded" or "insufficient_quota" or "credit_balance_exhausted" or "rate_limit_exceeded";

    public static string WithProviderError(string? result, ProviderErrorDetails details)
    {
        var summary = result is null ? new JsonObject() : JsonNode.Parse(result) as JsonObject ?? new JsonObject();
        summary["errorDetails"] = JsonSerializer.SerializeToNode(details, JsonSerializerOptions.Web);
        return summary.ToJsonString();
    }

    public static Task<int> FailQueuedSiblings(StudyDbContext db, BackgroundJob failed, AppException error, CancellationToken ct)
    {
        if (!failed.ParentJobId.HasValue || !BlocksBatch(error)) return Task.FromResult(0);
        var diagnostic = JsonSerializer.Serialize(new { errorDetails = error.ProviderError }, JsonSerializerOptions.Web);
        return db.Jobs.Where(x => x.UserId == failed.UserId && x.ParentJobId == failed.ParentJobId && x.Status == JobStatus.Queued)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Failed)
                .SetProperty(x => x.Error, "Lote interrompido antes desta chamada: " + error.Message)
                .SetProperty(x => x.Result, diagnostic).SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), ct);
    }

    private async Task Run(CancellationToken stoppingToken)
    {
        var warned = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
                var stale = DateTimeOffset.UtcNow.AddMinutes(-5);
                await db.Jobs.Where(x => x.Status == JobStatus.Processing && x.UpdatedAt < stale &&
                    x.Kind != JobKind.GenerateAllTopics && x.Kind != JobKind.ResearchContest && x.Kind != JobKind.GenerateSimulation && x.Kind != JobKind.GenerateTopicGuides)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Failed).SetProperty(x => x.LeaseId, (Guid?)null)
                        .SetProperty(x => x.Error, "Processamento interrompido. Solicite uma nova tentativa."), stoppingToken);
                await RefreshBatches(db, stoppingToken, scope.ServiceProvider.GetRequiredService<SimulationService>());
                var candidates = await CandidateIds(db, stoppingToken);
                foreach (var id in candidates)
                {
                    var lease = Guid.NewGuid();
                    if (!await TryClaim(db, id, lease, stoppingToken)) continue;
                    worked = true;
                    var job = await db.Jobs.SingleAsync(x => x.Id == id, stoppingToken);
                    logger.LogInformation("Tarefa {JobId} iniciada: {JobKind}, lote {BatchId}.", job.Id, job.Kind, job.ParentJobId);
                    scope.ServiceProvider.GetRequiredService<AiUserContext>().BackgroundUserId = job.UserId;
                    using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    var heartbeat = Heartbeat(id, lease, lifetime, heartbeatStop.Token);
                    try
                    {
                        try
                        {
                            await scope.ServiceProvider.GetRequiredService<AiWorkflows>().Process(job, lifetime.Token);
                            if (job.Status == JobStatus.Processing && job.Kind != JobKind.GenerateSimulation) job.Status = JobStatus.Completed;
                            if (job.Status == JobStatus.Completed) job.Error = null;
                        }
                        catch (AppException ex)
                        {
                            // Discard any uncommitted partial output before recording a failure.
                            db.ChangeTracker.Clear();
                            job = await db.Jobs.SingleAsync(x => x.Id == id && x.LeaseId == lease, lifetime.Token);
                            job.Status = job.Kind == JobKind.GenerateSimulationPart && ex.Status == 422 && ex.ProviderError is null && job.Attempts < 3
                                ? JobStatus.Queued : JobStatus.Failed;
                            job.Error = ex.Message;
                            if (ex.ProviderError is not null)
                                job.Result = WithProviderError(job.Result, ex.ProviderError);
                            await FailQueuedSiblings(db, job, ex, lifetime.Token);
                        }
                        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { throw; }
                        catch (DbUpdateConcurrencyException) { throw; }
                        catch (Exception ex)
                        {
                            logger.LogError("Falha no processamento {JobId}: {ErrorType}", job.Id, ex.GetType().Name);
                            db.ChangeTracker.Clear();
                            job = await db.Jobs.SingleAsync(x => x.Id == id && x.LeaseId == lease, lifetime.Token);
                            job.Status = JobStatus.Failed;
                            job.Error = "Não foi possível concluir o processamento. Verifique o arquivo ou tente novamente.";
                        }
                        job.UpdatedAt = DateTimeOffset.UtcNow;
                        await db.SaveChangesAsync(lifetime.Token);
                        logger.LogInformation("Tarefa {JobId} encerrada: {JobStatus}.", job.Id, job.Status);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        using var recovery = scopes.CreateScope();
                        await RequeueInterrupted(recovery.ServiceProvider.GetRequiredService<StudyDbContext>(), id, lease, CancellationToken.None);
                        logger.LogInformation("Tarefa {JobId} devolvida à fila durante a parada do processador; checkpoint preservado.", id);
                        throw;
                    }
                    finally
                    {
                        await heartbeatStop.CancelAsync();
                        await heartbeat;
                    }
                    break;
                }
                warned = false;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                if (!warned) logger.LogWarning("Processador aguardando banco disponível e migrations aplicadas: {ErrorType}", ex.GetType().Name);
                warned = true;
            }
            try { await Task.Delay(TimeSpan.FromMilliseconds(worked ? 100 : 2000), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }
    private async Task Heartbeat(Guid id, Guid lease, CancellationTokenSource lifetime, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
                var alive = await db.Jobs.Where(x => x.Id == id && x.LeaseId == lease && x.Status == JobStatus.Processing)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), ct);
                if (alive == 0) { await lifetime.CancelAsync(); return; }
                try { await RefreshBatches(db, ct, scope.ServiceProvider.GetRequiredService<SimulationService>()); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception error)
                {
                    // Progress reporting must not cancel a healthy task or its lease heartbeat.
                    logger.LogWarning("Não foi possível atualizar o resumo dos lotes: {ErrorType}.", error.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { await lifetime.CancelAsync(); }
    }
    public static async Task RefreshBatches(StudyDbContext db, CancellationToken ct, SimulationService? simulations = null)
    {
        var parents = await db.Jobs.Where(x => x.Status == JobStatus.Processing &&
            (x.Kind == JobKind.GenerateAllTopics || x.Kind == JobKind.ResearchContest || x.Kind == JobKind.GenerateSimulation || x.Kind == JobKind.GenerateTopicGuides)).ToListAsync(ct);
        foreach (var parent in parents)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var lease = Guid.NewGuid();
            var previous = parent.LeaseId;
            var claimed = await db.Jobs.Where(x => x.Id == parent.Id && x.Status == JobStatus.Processing && x.LeaseId == previous)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseId, lease), ct);
            if (claimed == 0) continue;
            db.Entry(parent).Property(x => x.LeaseId).CurrentValue = lease;
            db.Entry(parent).Property(x => x.LeaseId).OriginalValue = lease;
            var children = await db.Jobs.AsNoTracking().Where(x => x.ParentJobId == parent.Id).ToListAsync(ct);
            if (children.Count == 0) continue;
            JobBatchProgress.Refresh(parent, children);
            if (parent.Kind == JobKind.GenerateSimulation && parent.Status == JobStatus.Completed)
            {
                if (simulations is null) throw new InvalidOperationException("Serviço de simulados necessário.");
                if (!await simulations.Assemble(parent, children, ct))
                {
                    var regenerating = await db.Jobs.AnyAsync(x => x.ParentJobId == parent.Id && x.Status == JobStatus.Queued, ct);
                    // A tracked child changed by Assemble has not been saved yet.
                    regenerating |= db.ChangeTracker.Entries<BackgroundJob>().Any(e => e.Entity.ParentJobId == parent.Id && e.Entity.Status == JobStatus.Queued);
                    parent.Status = regenerating ? JobStatus.Processing : JobStatus.Partial;
                    parent.Error = regenerating ? null : "Não foi possível obter todas as questões inéditas. Consulte as tarefas com falha.";
                    parent.Result = JsonSerializer.Serialize(new { total = children.Count, processed = children.Count - 1,
                        completed = children.Count - 1, failed = regenerating ? 0 : 1,
                        message = regenerating ? "Gerando novas perguntas e respostas para substituir conteúdo repetido." : "Geração incompleta; nenhuma prova parcial foi liberada." });
                }
            }
            parent.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }
}
