using System.Text.Json;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed class SimulationService(INoticeRepository notices, IStudyRepository studies, ITopicRepository topics,
    IJobRepository repository, JobService jobs, IAiClient ai,
    INoticeFileStorage storage, IPdfTextExtractor pdf, IUnitOfWork unitOfWork)
{
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)!;
    private async Task<ExamNotice> Contest(string userId, Guid id, CancellationToken ct) =>
        await notices.FindAsync(userId, id, ct) ?? throw new AppException(404, "Concurso não encontrado.");
    public async Task<BackgroundJob> Analyze(string userId, Guid contestId, CancellationToken ct)
    {
        await Contest(userId, contestId, ct);
        return await jobs.Enqueue(userId, JobKind.AnalyzeSimulation, contestId, ct, contestId);
    }
    public async Task<BackgroundJob> Generate(string userId, CreateSimulationInput input, CancellationToken ct)
    {
        await Contest(userId, input.ContestId, ct);
        var plan = input.Plan ?? await Template(userId, input.ContestId, ct);
        if (plan is null) return await jobs.Enqueue(userId, JobKind.PrepareSimulation, input.ContestId, ct, input.ContestId);
        await Validate(userId, input.ContestId, plan, ct);
        return await jobs.Batch(userId, input.ContestId, JobKind.GenerateSimulation, Parts(input.ContestId, plan), ct, payload: plan);
    }
    private static IEnumerable<(JobKind Kind, object Payload, string Label)> Parts(Guid contestId, SimulationPlan plan) =>
        plan.Sections.SelectMany((section, index) =>
            Enumerable.Range(0, (section.Count + 4) / 5).Select(chunk =>
                (JobKind.GenerateSimulationPart, (object)new SimulationPartInput(contestId, index, chunk * 5,
                    Math.Min(5, section.Count - chunk * 5), section), $"{section.Name} · {chunk * 5 + 1}–{Math.Min(section.Count, chunk * 5 + 5)}")));
    public async Task<SimulationPlan?> Template(string userId, Guid contestId, CancellationToken ct)
    {
        await Contest(userId, contestId, ct);
        var latest = await repository.LatestSimulationBatchAsync(userId, contestId, ct);
        return latest is null ? null : Read<SimulationPlan>(latest.Payload);
    }
    private async Task Validate(string userId, Guid contestId, SimulationPlan plan, CancellationToken ct)
    {
        if (plan is null || plan.Sections is null || plan.Sections.Length is < 1 or > 40 ||
            plan.TotalQuestions is < 1 or > 300 || plan.DurationMinutes is < 0 or > 1440 ||
            plan.Sections.Any(s => s is null || s.Count is < 1 or > 300 || s.Weight is <= 0 or > 1000 ||
                s.TopicIds is null || s.TopicIds.Length == 0) || plan.Sections.Sum(s => s.Count) != plan.TotalQuestions)
            throw new AppException(400, "Confira o plano: 1 a 300 questões, soma por disciplina igual ao total, pesos positivos e temas selecionados. Duração zero significa sem cronômetro.");
        if (plan.Sections.Select(s => StudyRules.Normalize(s.Name ?? "")).Distinct().Count() != plan.Sections.Length)
            throw new AppException(400, "Não repita disciplinas no plano.");
        foreach (var section in plan.Sections)
        {
            Guard.Text(section.Name, "Disciplina", 120);
            foreach (var id in section.TopicIds.Distinct())
            {
                var topic = await topics.FindAsync(userId, id, ct);
                if (topic is null || topic.ContestId != contestId)
                    throw new AppException(400, "Selecione somente temas deste concurso e da sua conta.");
            }
        }
    }
    public async Task<IReadOnlyList<SimulationSummary>> List(string userId, Guid contestId, CancellationToken ct)
    {
        await Contest(userId, contestId, ct);
        var result = new List<SimulationSummary>();
        foreach (var session in await studies.ListSimulationsAsync(userId, contestId, ct))
        {
            var plan = Read<SimulationPlan>(session.SimulationPlan!);
            var deadline = Deadline(session, plan);
            if (session.FinishedAt is null && deadline.HasValue && deadline <= DateTimeOffset.UtcNow)
            {
                await studies.FinishSimulationAsync(userId, session.Id, deadline.Value, ct);
                session.FinishedAt = deadline.Value;
            }
            result.Add(new(session.Id, session.CreatedAt, session.StartedAt, session.FinishedAt, plan.TotalQuestions,
                session.FinishedAt.HasValue ? "Finished" : "Pending"));
        }
        return result;
    }
    private async Task<StudySession> Require(string userId, Guid id, CancellationToken ct)
    {
        var session = await studies.FindAsync(userId, id, ct);
        if (session?.SimulationPlan is null) throw new AppException(404, "Simulado não encontrado.");
        return session;
    }
    private static DateTimeOffset? Deadline(StudySession session, SimulationPlan plan) =>
        session.StartedAt.HasValue && plan.DurationMinutes > 0 ? session.StartedAt.Value.AddMinutes(plan.DurationMinutes) : null;
    public async Task<SimulationResponse> Get(string userId, Guid id, CancellationToken ct)
    {
        var session = await Require(userId, id, ct);
        var plan = Read<SimulationPlan>(session.SimulationPlan!);
        var deadline = Deadline(session, plan);
        if (session.FinishedAt is null && deadline.HasValue && deadline <= DateTimeOffset.UtcNow)
        {
            await studies.FinishSimulationAsync(userId, id, deadline.Value, ct);
            session = await Require(userId, id, ct);
        }
        var finished = session.FinishedAt.HasValue;
        var items = session.StartedAt is null ? [] : session.Items.OrderBy(i => i.Position).Select(i =>
        {
            var view = StudyService.ItemView(i);
            var snapshot = QuestionSnapshot.Parse(i.Snapshot);
            return view with { IsCorrect = finished ? i.IsCorrect : null,
                CorrectAlternativeId = finished ? snapshot.CorrectAlternativeId : null,
                Explanation = finished ? snapshot.Rationale : null,
                PreparedExplanation = finished ? snapshot.Rationale : null };
        }).ToArray();
        return new(session.Id, session.ContestId, plan, session.StartedAt, session.FinishedAt, deadline, items,
            finished ? Score(plan, session.Items) : null);
    }
    public async Task<SimulationResponse> Start(string userId, Guid id, CancellationToken ct)
    {
        await Require(userId, id, ct);
        await studies.StartSimulationAsync(userId, id, DateTimeOffset.UtcNow, ct);
        return await Get(userId, id, ct);
    }
    public async Task<SimulationResponse> Retake(string userId, Guid id, CancellationToken ct)
    {
        var view = await Get(userId, id, ct);
        if (!view.FinishedAt.HasValue) throw new AppException(409, "Finalize o simulado antes de refazê-lo.");
        var original = await Require(userId, id, ct);
        var copy = new StudySession { UserId = userId, ContestId = original.ContestId, SimulationPlan = original.SimulationPlan };
        copy.Items = original.Items.OrderBy(i => i.Position).Select(i => new StudyItem
        {
            StudySessionId = copy.Id, QuestionId = i.QuestionId, Position = i.Position, Snapshot = i.Snapshot
        }).ToList();
        studies.Add(copy);
        await unitOfWork.SaveChangesAsync(ct);
        return await Get(userId, copy.Id, ct);
    }
    public async Task<SimulationResponse> Finish(string userId, Guid id, CancellationToken ct)
    {
        var session = await Require(userId, id, ct);
        if (session.StartedAt is null) throw new AppException(409, "Inicie o simulado antes de finalizar.");
        await studies.FinishSimulationAsync(userId, id, DateTimeOffset.UtcNow, ct);
        return await Get(userId, id, ct);
    }
    public async Task<SimulationResponse> Answer(string userId, Guid id, Guid itemId, Guid choice, CancellationToken ct)
    {
        var session = await Require(userId, id, ct);
        var item = session.Items.SingleOrDefault(i => i.Id == itemId) ?? throw new AppException(404, "Questão não encontrada.");
        if (item.SelectedAlternativeId == choice) return await Get(userId, id, ct);
        if (item.SelectedAlternativeId.HasValue) throw new AppException(409, "Essa questão já foi respondida.");
        if (session.StartedAt is null || session.FinishedAt.HasValue) throw new AppException(409, "O simulado não está em andamento.");
        bool correct;
        try { correct = StudyRules.Correct(QuestionSnapshot.Parse(item.Snapshot), choice); }
        catch (ArgumentException ex) { throw new AppException(400, ex.Message); }
        var deadline = Deadline(session, Read<SimulationPlan>(session.SimulationPlan!));
        if (!await studies.RecordSimulationAnswerAsync(userId, id, itemId, choice, correct, DateTimeOffset.UtcNow, deadline, ct))
        {
            var current = await Get(userId, id, ct);
            if (current.Items.Single(i => i.Id == itemId).SelectedAlternativeId != choice)
                throw new AppException(409, "A resposta não foi salva: o tempo encerrou, o simulado foi finalizado ou a questão já foi respondida.");
            return current;
        }
        return await Get(userId, id, ct);
    }
    public static SimulationResult Score(SimulationPlan plan, IReadOnlyList<StudyItem> items)
    {
        var offset = 0;
        var sections = plan.Sections.Select(s =>
        {
            var slice = items.Where(i => i.Position >= offset && i.Position < offset + s.Count).ToArray();
            offset += s.Count;
            var correct = slice.Count(i => i.IsCorrect == true);
            var answered = slice.Count(i => i.SelectedAlternativeId.HasValue);
            return new SimulationSectionScore(s.Name, s.Count, answered, correct, correct * s.Weight, s.Count * s.Weight,
                correct * 100m / s.Count < 70 ? $"Priorize {s.Name}: revise os conceitos das questões erradas e refaça exercícios desses assuntos." :
                $"Mantenha a prática de {s.Name} e revise os erros pontuais.");
        }).ToArray();
        var earned = sections.Sum(s => s.Earned);
        var maximum = sections.Sum(s => s.Maximum);
        return new(decimal.Round(100m * earned / maximum, 2), earned, maximum, sections.Sum(s => s.Correct),
            sections.Sum(s => s.Total - s.Answered), sections,
            "Nota ponderada de 0 a 100; questões em branco valem zero. Priorize as disciplinas com menor aproveitamento e consulte as explicações abaixo. Esta nota não declara aprovação no concurso.");
    }
    public async Task Process(BackgroundJob job, CancellationToken ct)
    {
        if (job.Kind == JobKind.PrepareSimulation)
        {
            await ExtractPlan(job, ct);
            using var extracted = JsonDocument.Parse(job.Result!);
            var plan = JsonSerializer.Deserialize<SimulationPlan>(extracted.RootElement.GetProperty("plan"), JsonSerializerOptions.Web)!;
            try { await Validate(job.UserId, job.ContestId!.Value, plan, ct); }
            catch (AppException ex)
            {
                job.Status = JobStatus.Failed;
                job.Error = "O edital não permitiu montar uma prova completa automaticamente. Confira o plano extraído e complete os dados: " + ex.Message;
                return;
            }
            job.Kind = JobKind.GenerateSimulation; job.Payload = JsonSerializer.Serialize(plan);
            var parts = Parts(job.ContestId!.Value, plan).ToArray();
            foreach (var part in parts) repository.Add(new BackgroundJob { UserId = job.UserId, ContestId = job.ContestId,
                ParentJobId = job.Id, Kind = part.Kind, Label = part.Label, Payload = JsonSerializer.Serialize(part.Payload) });
            job.Status = JobStatus.Processing;
            job.Result = JsonSerializer.Serialize(new { total = parts.Length, processed = 0, completed = 0, failed = 0,
                message = "Plano extraído do edital. Gerando a prova completa com perguntas e respostas inéditas." });
            return;
        }
        if (job.Kind == JobKind.AnalyzeSimulation) { await ExtractPlan(job, ct); return; }
        var input = Read<SimulationPartInput>(job.Payload);
        var contest = await Contest(job.UserId, input.ContestId, ct);
        var names = new List<string>();
        foreach (var id in input.Section.TopicIds) names.Add((await topics.FindAsync(job.UserId, id, ct))!.Name);
        var published = (await studies.SimulationSnapshotsAsync(job.UserId, input.ContestId, ct)).Select(QuestionSnapshot.Parse).ToArray();
        var previous = published.ToList();
        if (job.ParentJobId.HasValue)
            foreach (var sibling in await repository.ChildrenAsync(job.UserId, job.ParentJobId.Value, ct))
                if (sibling.Id != job.Id && sibling.Status == JobStatus.Completed && sibling.Result is not null)
                    previous.AddRange(Read<SimulationPartResult>(sibling.Result).Questions);
        if (job.Checkpoint is not null) previous.AddRange(Read<SimulationPartResult>(job.Checkpoint).Questions);
        var priorStatements = previous.Select(q => StudyRules.Normalize(q.Statement)).ToHashSet();
        var priorAlternatives = published.Select(q => AlternativeKey(q.Alternatives.Select(a => a.Text))).ToHashSet();
        var context = NoveltyContext(previous, input.Section.TopicIds);
        var batch = await ai.Structured<GeneratedBatch>(
            "Crie exatamente count questões autorais INÉDITAS de múltipla escolha, cada uma com 4 ou 5 alternativas diferentes e uma única correta. correctIndex começa em zero. Inclua rationale com explicação pedagógica da resposta e das alternativas incorretas. Use os assuntos fornecidos e a banca apenas como estilo; identifique a autoria como IA. Sua tarefa exclusiva é o intervalo informado; não gere as demais posições. Distribua os assuntos ao longo do intervalo. Não reutilize perguntas, cenários, conjuntos de alternativas ou exemplos numéricos de previousQuestions; não faça apenas paráfrases ou trocas de ordem. Produza perguntas e respostas novas, mantendo o conteúdo do edital. O identificador da prova e o da execução distinguem esta nova prova das anteriores. Não invente fontes.",
            new { examId = job.ParentJobId, taskId = job.Id, runId = Guid.NewGuid(), input.Section.Name, input.Offset, input.Count,
                topics = names, boardStyle = contest.Board, contest.Role, previousQuestions = context },
            AiSchema.Object(("questions", AiSchema.Array(AiWorkflows.QuestionSchema))), ct);
        if (batch.Questions?.Length != input.Count) throw new AppException(422, "A IA não completou a quantidade desta parte. Repita somente esta tarefa.");
        var output = new List<QuestionSnapshot>();
        foreach (var q in batch.Questions)
        {
            Guard.Text(q.Statement, "Enunciado", 20000, 10);
            Guard.Text(q.Rationale, "Explicação", 20000, 10);
            if (q.Alternatives is null || q.Alternatives.Length is < 2 or > 6 || q.CorrectIndex < 0 || q.CorrectIndex >= q.Alternatives.Length)
                throw new AppException(422, "A IA retornou alternativas ou gabarito inválidos.");
            foreach (var option in q.Alternatives) Guard.Text(option, "Alternativa", 5000);
            if (q.Alternatives.Select(StudyRules.Normalize).Distinct().Count() != q.Alternatives.Length ||
                output.Any(x => StudyRules.Normalize(x.Statement) == StudyRules.Normalize(q.Statement)) ||
                priorStatements.Contains(StudyRules.Normalize(q.Statement)) || priorAlternatives.Contains(AlternativeKey(q.Alternatives)))
                throw new AppException(422, "A IA repetiu uma pergunta ou um conjunto de respostas. Esta parte precisa de conteúdo inédito.");
            var validation = await ai.Structured<ValidationResult>(
                "Resolva independentemente a questão. Verifique se há exatamente uma alternativa correta e se a justificativa é coerente. Rejeite ambiguidades e erros factuais. Compare com previousQuestions e rejeite perguntas repetidas ou equivalentes, paráfrases superficiais e reaproveitamento das mesmas respostas/cenários. Questões podem abordar o mesmo tema, mas devem propor um desafio diferente. valid só é true se também for inédita; correctIndex começa em zero.",
                new { q.Statement, q.Alternatives, q.Rationale, previousQuestions = context }, AiSchema.Object(("valid", AiSchema.Boolean),
                    ("correctIndex", AiSchema.Integer), ("reason", AiSchema.Text)), ct);
            if (!validation.Valid || validation.CorrectIndex != q.CorrectIndex)
                throw new AppException(422, "Uma questão desta parte não passou pela revisão independente. Repita esta tarefa.");
            var options = q.Alternatives.Select((text, position) => new OptionSnapshot(Guid.NewGuid(), position, text)).ToList();
            output.Add(new(Guid.NewGuid(), 1, q.Statement, QuestionOrigin.AiGenerated, contest.Board, contest.Title, contest.Role,
                null, null, "Simulado autoral", options[q.CorrectIndex].Id, options, input.Section.TopicIds.ToList(),
                contest.Id, Rationale: q.Rationale, Model: ai.Model, PromptVersion: "simulation-v2-novelty"));
        }
        job.Result = JsonSerializer.Serialize(new SimulationPartResult(output.ToArray()), JsonSerializerOptions.Web);
    }
    private static string AlternativeKey(IEnumerable<string> alternatives) =>
        string.Join('\0', alternatives.Select(StudyRules.Normalize).Order(StringComparer.Ordinal));
    private sealed record PriorQuestion(string Statement, string[] Alternatives);
    private static PriorQuestion[] NoveltyContext(IEnumerable<QuestionSnapshot> previous, IReadOnlyCollection<Guid> topicIds)
    {
        var result = new List<PriorQuestion>();
        var size = 0;
        foreach (var question in previous.Where(q => q.TopicIds.Any(topicIds.Contains)))
        {
            var item = new PriorQuestion(question.Statement[..Math.Min(question.Statement.Length, 2000)],
                question.Alternatives.Select(a => a.Text[..Math.Min(a.Text.Length, 800)]).ToArray());
            size += item.Statement.Length + item.Alternatives.Sum(a => a.Length);
            if (size > 32000) break;
            result.Add(item);
        }
        return result.ToArray();
    }
    private async Task ExtractPlan(BackgroundJob job, CancellationToken ct)
    {
        var contest = await Contest(job.UserId, Read<Guid>(job.Payload), ct);
        await using var stream = await storage.OpenReadAsync(contest.StorageName, ct);
        var pages = await pdf.ExtractAsync(stream, ct);
        if (pages.Sum(p => p.Text.Trim().Length) < 100) throw new AppException(422, "PDF sem texto suficiente para extrair o plano da prova.");
        var result = await ai.Structured<SimulationPlan>(
            "Extraia o plano da prova objetiva de múltipla escolha do cargo selecionado: totalQuestions, durationMinutes e sections com name, count, weight, page e evidence literal comprovando a distribuição/peso. Não confunda questões, pontos e número de temas. Use zero para quantidade/duração/peso desconhecidos; nunca invente distribuição. topicIds deve ser sempre vazio: o sistema fará o vínculo. notes deve explicar lacunas, pesos desconhecidos, etapas que não são objetivas e critérios especiais (penalização, mínimos por disciplina etc.) não representados pela nota ponderada simples. Campos sem evidência ficam zerados. Se o formato não for múltipla escolha, informe a incompatibilidade em notes e não crie sections.",
            new { contest.Role, pages }, AiSchema.Object(("totalQuestions", AiSchema.Integer), ("durationMinutes", AiSchema.Integer),
                ("sections", AiSchema.Array(AiSchema.Object(("name", AiSchema.Text), ("count", AiSchema.Integer),
                    ("weight", new { type = "number" }), ("topicIds", AiSchema.Array(AiSchema.Text)),
                    ("page", AiSchema.Integer), ("evidence", AiSchema.Text)))), ("notes", AiSchema.Text)), ct);
        var available = await topics.ListAsync(job.UserId, ct, contest.Id);
        var sections = (result.Sections ?? []).Take(40).Select(s =>
        {
            var verified = pages.Any(p => p.Page == s.Page && !string.IsNullOrWhiteSpace(s.Evidence) &&
                StudyRules.Normalize(p.Text).Contains(StudyRules.Normalize(s.Evidence), StringComparison.Ordinal));
            var roots = available.Where(t => StudyRules.Normalize(t.Name) == StudyRules.Normalize(s.Name)).Select(t => t.Id).ToHashSet();
            return s with { Count = verified ? s.Count : 0, Weight = verified ? s.Weight : 0,
                TopicIds = available.Where(t => roots.Contains(t.Id) || t.ParentId.HasValue && roots.Contains(t.ParentId.Value)).Select(t => t.Id).ToArray(),
                Evidence = verified ? s.Evidence : "Sem trecho literal confirmado; preencha manualmente." };
        }).ToArray();
        job.Result = JsonSerializer.Serialize(new { plan = result with { Sections = sections },
            message = "Confira os dados e as evidências antes de gerar. Complete campos desconhecidos e selecione os temas de cada disciplina." }, JsonSerializerOptions.Web);
    }
    public async Task<bool> Assemble(BackgroundJob parent, IReadOnlyList<BackgroundJob> children, CancellationToken ct)
    {
        // The worker owns a transaction here. Protect the final novelty check against concurrent new proofs.
        await studies.LockSimulationPublicationAsync(parent.UserId, parent.ContestId!.Value, ct);
        var published = (await studies.SimulationSnapshotsAsync(parent.UserId, parent.ContestId.Value, ct)).Select(QuestionSnapshot.Parse).ToArray();
        var priorStatements = published.Select(q => StudyRules.Normalize(q.Statement)).ToHashSet();
        var priorAlternatives = published.Select(q => AlternativeKey(q.Alternatives.Select(a => a.Text))).ToHashSet();
        var plan = Read<SimulationPlan>(parent.Payload);
        var session = new StudySession { UserId = parent.UserId, ContestId = parent.ContestId, GenerationJobId = parent.Id,
            SimulationPlan = parent.Payload };
        var seen = new HashSet<string>();
        foreach (var child in children.OrderBy(c => Read<SimulationPartInput>(c.Payload).SectionIndex).ThenBy(c => Read<SimulationPartInput>(c.Payload).Offset))
        {
            var part = Read<SimulationPartResult>(child.Result!);
            if (part.Questions.Any(q => !seen.Add(StudyRules.Normalize(q.Statement)) || priorStatements.Contains(StudyRules.Normalize(q.Statement)) ||
                priorAlternatives.Contains(AlternativeKey(q.Alternatives.Select(a => a.Text)))))
            {
                var tracked = (await repository.FindAsync(parent.UserId, child.Id, ct))!;
                tracked.Status = tracked.Attempts < 3 ? JobStatus.Queued : JobStatus.Failed;
                tracked.Checkpoint = tracked.Result; tracked.Result = null;
                tracked.Error = "Esta parte repetiu uma pergunta ou conjunto de respostas. Gerando conteúdo inédito, respeitando o limite de tentativas.";
                return false;
            }
            foreach (var question in part.Questions) session.Items.Add(new StudyItem { StudySessionId = session.Id,
                QuestionId = question.Id, Position = session.Items.Count, Snapshot = question.Serialize() });
        }
        if (session.Items.Count != plan.TotalQuestions) throw new AppException(422, "A quantidade gerada diverge do plano.");
        studies.Add(session);
        parent.Result = JsonSerializer.Serialize(new { sessionId = session.Id, total = children.Count, processed = children.Count,
            completed = children.Count, failed = 0, message = "Simulado pronto. Abra a aba Simulados para iniciar." });
        return true;
    }
}
