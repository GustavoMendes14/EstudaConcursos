using System.Text.Json;
using EstudaConcursos.Domain;
using EstudaConcursos.Application.Abstractions;

namespace EstudaConcursos.Application;

public sealed record GenerateInput(Guid TopicId, string Board, int Count = 5, Guid? ContestId = null, bool AllTopics = false);
public sealed record SearchInput(Guid TopicId, string Board, Guid? ContestId = null, int Count = 10, bool AllTopics = false, string? BoardFilter = null);
public sealed record GeneratedQuestion(string Statement, string[] Alternatives, int CorrectIndex, string Rationale);
public sealed record GeneratedBatch(GeneratedQuestion[] Questions);
public sealed record GenerationCheckpoint(GeneratedBatch Batch, int Processed, int Accepted, string? Model = null,
    string? PromptVersion = null);
public sealed record ValidationResult(bool Valid, int CorrectIndex, string Reason);
public sealed record ExtractedTopic(string Name, string ParentName, int Page, string Evidence);
public sealed record NoticeAnalysis(string Title, string Board, string[] Roles, ExtractedTopic[] Topics);
public sealed record SourceCandidate(string Title, string Url, string Description);
public sealed record SourceSearchResult(SourceCandidate[] Sources);
public sealed class AiWorkflows(INoticeRepository notices, IStudyRepository studies, IUnitOfWork unitOfWork,
    IAiClient ai, TopicService topics, QuestionService questions, JobService jobs,
    INoticeFileStorage storage, IPdfTextExtractor pdfExtractor, PreviousExamSearch? previousExams = null,
    SimulationService? simulations = null, TopicGuideService? guides = null)
{
    public static readonly object QuestionSchema = AiSchema.Object(("statement", AiSchema.Text),
        ("alternatives", AiSchema.Array(AiSchema.Text)), ("correctIndex", AiSchema.Integer), ("rationale", AiSchema.Text));
    public async Task<BackgroundJob> RequestGeneration(string userId, GenerateInput input, CancellationToken ct)
    {
        if (input.Count is < 1 or > 5)
            throw new AppException(400, "Gere de 1 a 5 questões por solicitação.");
        if (input.AllTopics)
        {
            if (!input.ContestId.HasValue) throw new AppException(400, "Selecione o concurso para gerar questões de todos os temas.");
            var contest = await RequireContest(userId, input.ContestId.Value, ct);
            var all = await topics.List(userId, ct, contest.Id);
            var board = Guard.Text(contest.Board, "Banca do concurso", 150);
            return await jobs.Batch(userId, contest.Id, JobKind.GenerateAllTopics,
                all.Select(t => (JobKind.GenerateQuestions, (object)new GenerateInput(t.Id, board, input.Count, contest.Id), t.Name)), ct);
        }
        var topic = await topics.Require(userId, input.TopicId, ct);
        if (input.ContestId.HasValue && topic.ContestId != input.ContestId) throw new AppException(400, "Tema de outro concurso.");
        var selected = topic.ContestId.HasValue ? await RequireContest(userId, topic.ContestId.Value, ct) : null;
        var safe = input with
        {
            ContestId = topic.ContestId, Board = Guard.Text(selected?.Board ?? input.Board, "Banca de referência", 150)
        };
        return await jobs.Enqueue(userId, JobKind.GenerateQuestions, safe, ct, topic.ContestId);
    }
    public async Task<BackgroundJob> RequestSearch(string userId, SearchInput input, CancellationToken ct)
    {
        PreviousExamSearch.ValidateCount(input.Count);
        if (input.AllTopics)
        {
            if (!input.ContestId.HasValue) throw new AppException(400, "Selecione o concurso para buscar questões de todos os temas.");
            return await RequestContestSearch(userId, input.ContestId.Value, ct, count: input.Count, boardFilter: input.BoardFilter);
        }
        var topic = await topics.Require(userId, input.TopicId, ct);
        if (input.ContestId.HasValue && topic.ContestId != input.ContestId) throw new AppException(400, "Tema de outro concurso.");
        var contest = topic.ContestId.HasValue ? await RequireContest(userId, topic.ContestId.Value, ct) : null;
        var board = ExamBoardRules.Resolve(input.BoardFilter, contest?.Board ?? input.Board);
        if (contest is not null) (previousExams ?? throw new AppException(503, "Pesquisa de questões indisponível.")).RequireSources(contest, board);
        var safe = input with
        {
            ContestId = topic.ContestId, Board = board
        };
        return await jobs.Enqueue(userId, JobKind.SearchSources, safe, ct, topic.ContestId);
    }
    private async Task<ExamNotice> RequireContest(string userId, Guid id, CancellationToken ct) =>
        await notices.FindAsync(userId, id, ct) ?? throw new AppException(404, "Concurso não encontrado.");
    public async Task<BackgroundJob> RequestContestSearch(string userId, Guid id, CancellationToken ct, bool automatic = false, int count = 10, string? boardFilter = null)
    {
        PreviousExamSearch.ValidateCount(count);
        var contest = await RequireContest(userId, id, ct);
        var board = ExamBoardRules.Resolve(boardFilter, contest.Board);
        if (previousExams is null) throw new AppException(503, "Pesquisa de questões indisponível.");
        previousExams.RequireSources(contest, board);
        var all = await topics.List(userId, ct, id);
        return await jobs.Batch(userId, id, JobKind.ResearchContest,
            all.Select(t => (JobKind.SearchSources, (object)new SearchInput(t.Id, board, id, count, BoardFilter: boardFilter), t.Name)),
            ct, automatic, new SearchInput(Guid.Empty, board, id, count, true, boardFilter));
    }
    public async Task Process(BackgroundJob job, CancellationToken ct)
    {
        switch (job.Kind)
        {
            case JobKind.GenerateTopicGuide:
                await (guides ?? throw new AppException(503, "Biblioteca de temas indisponível.")).Process(job, ct);
                break;
            case JobKind.AnalyzeSimulation:
            case JobKind.PrepareSimulation:
            case JobKind.GenerateSimulationPart:
                await (simulations ?? throw new AppException(503, "Simulados indisponíveis.")).Process(job, ct);
                break;
            case JobKind.GenerateQuestions:
                await Generate(job, ct);
                break;
            case JobKind.AnalyzeNotice:
                await Analyze(job, ct);
                break;
            case JobKind.SearchSources:
                await Search(job, ct);
                break;
        }
    }
    private async Task Generate(BackgroundJob job, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<GenerateInput>(job.Payload)!;
        var topic = await topics.Require(job.UserId, input.TopicId, ct);
        var contest = topic.ContestId.HasValue ? await RequireContest(job.UserId, topic.ContestId.Value, ct) : null;
        var checkpoint = job.Checkpoint is null ? null : JsonSerializer.Deserialize<GenerationCheckpoint>(job.Checkpoint);
        var batch = checkpoint?.Batch ?? await ai.Structured<GeneratedBatch>(
            "Crie questões autorais de múltipla escolha para concursos, uma única alternativa correta por questão. Não copie nem atribua questões a concursos reais. Use a banca somente como referência de estilo. correctIndex começa em zero. Gere junto com cada questão, em rationale, uma explicação didática pronta: apresente o raciocínio da alternativa correta e explique por que as demais estão erradas; inclua um exemplo breve quando útil. A explicação será mostrada após a resposta do aluno. Evite legislação ou fatos cuja vigência seja incerta e não invente referências.",
            new
            {
                topic = topic.Name,
                boardStyle = input.Board,
                count = input.Count
            },
            AiSchema.Object(("questions", AiSchema.Array(QuestionSchema))), ct);
        if (batch.Questions is null || batch.Questions.Any(q => q is null) ||
            batch.Questions.Select(q => StudyRules.Normalize(q.Statement ?? "")).Distinct().Count() != batch.Questions.Length)
            throw new AppException(422, "A IA retornou questões repetidas ou inválidas. Solicite uma nova geração.");
        var accepted = checkpoint?.Accepted ?? 0;
        var processed = checkpoint?.Processed ?? 0;
        var generationModel = checkpoint?.Model ?? ai.Model;
        var promptVersion = checkpoint is null ? "prompt:questions-v2-explanation" : checkpoint.PromptVersion ?? "prompt:questions-v1";
        job.Checkpoint = JsonSerializer.Serialize(new GenerationCheckpoint(batch, processed, accepted, generationModel, promptVersion));
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
        foreach (var q in batch.Questions.Take(input.Count).Skip(processed))
        {
            var validation = await ai.Structured<ValidationResult>(
                "Resolva a questão independentemente e avalie se existe exatamente uma alternativa correta e enunciado suficiente. Confira se rationale explica corretamente o gabarito e as alternativas. valid deve ser false para explicação ausente ou incoerente, ambiguidades, erros factuais ou alternativas equivalentes. correctIndex começa em zero.",
                new
                {
                    q.Statement,
                    q.Alternatives,
                    q.Rationale
                }, AiSchema.Object(("valid", AiSchema.Boolean),
                    ("correctIndex", AiSchema.Integer), ("reason", AiSchema.Text)), ct);
            if (validation.Valid && validation.CorrectIndex == q.CorrectIndex)
            {
                try
                {
                    var rationale = Guard.Text(q.Rationale, "Explicação", 20000, 10);
                    await questions.Save(job.UserId, q.Statement, q.Alternatives, q.CorrectIndex, [topic.Id],
                        QuestionOrigin.AiGenerated, input.Board, contest?.Title ?? "Questão autoral", contest?.Role ?? "", null, null,
                        promptVersion, generationModel, rationale, ct, topic.ContestId, commit: false);
                    accepted++;
                }
                catch (AppException) { /* Conteúdo rejeitado pela validação estrutural não fica disponível. */ }
            }
            processed++;
            job.Checkpoint = JsonSerializer.Serialize(new GenerationCheckpoint(batch, processed, accepted, generationModel, promptVersion));
            job.UpdatedAt = DateTimeOffset.UtcNow;
            await unitOfWork.SaveChangesAsync(ct);
        }
        job.Status = accepted == input.Count ? JobStatus.Completed : JobStatus.Partial;
        job.Result = JsonSerializer.Serialize(new
        {
            accepted,
            requested = input.Count,
            message = $"{accepted} questão(ões) aprovada(s) pelas verificações automáticas. Conteúdo gerado por IA pode conter erros."
        });
    }
    private async Task Analyze(BackgroundJob job, CancellationToken ct)
    {
        var noticeId = JsonSerializer.Deserialize<Guid>(job.Payload);
        var notice = await notices.FindAsync(job.UserId, noticeId, ct) ?? throw new AppException(404, "Edital não encontrado.");
        await using var content = await storage.OpenReadAsync(notice.StorageName, ct);
        var pages = await pdfExtractor.ExtractAsync(content, ct);
        var pageTexts = pages.ToDictionary(page => page.Page, page => page.Text);
        if (pageTexts.Values.Sum(x => x.Trim().Length) < 100)
            throw new AppException(422, "O PDF não possui texto extraível. O reconhecimento de PDFs digitalizados (OCR) ainda precisa ser integrado; envie um PDF com texto.");
        var result = await ai.Structured<NoticeAnalysis>(
            "Extraia somente disciplinas e assuntos do conteúdo programático do cargo solicitado. Preserve nomes específicos e use parentName para a disciplina, ou vazio para um tema raiz. name e parentName devem ter no máximo 150 caracteres cada. Use nomes concisos e divida listas extensas em assuntos individuais; não use o parágrafo inteiro como nome. Retorne page e evidence com um trecho literal da página que comprove cada assunto. Não extraia regras de inscrição como matérias. Liste os cargos encontrados; se houver vários e nenhum foi selecionado, retorne topics vazio. Campos desconhecidos devem ser vazios.",
            new
            {
                selectedRole = notice.Role,
                pages
            }, AiSchema.Object(("title", AiSchema.Text), ("board", AiSchema.Text),
                ("roles", AiSchema.Array(AiSchema.Text)), ("topics", AiSchema.Array(AiSchema.Object(
                    ("name", AiSchema.BoundedText(150)), ("parentName", AiSchema.BoundedText(150)), ("page", AiSchema.Integer), ("evidence", AiSchema.Text))))), ct);
        if (string.IsNullOrWhiteSpace(notice.Role) && result.Roles.Length > 1)
            throw new AppException(422, "O edital contém vários cargos. Reenvie selecionando o cargo: " + string.Join(", ", result.Roles.Take(8)));
        notice.Title = result.Title;
        notice.Board = result.Board;
        if (string.IsNullOrWhiteSpace(notice.SourceDomains) && notice.Board.Contains("VUNESP", StringComparison.OrdinalIgnoreCase))
            notice.SourceDomains = "vunesp.com.br";
        var rejected = 0;
        var rejectedNames = 0;
        foreach (var extracted in result.Topics.Take(300))
        {
            var name = extracted.Name?.Trim() ?? "";
            var parentName = extracted.ParentName?.Trim() ?? "";
            if (name.Length is < 1 or > 150 || parentName.Length > 150)
            {
                rejected++; rejectedNames++;
                continue;
            }
            if (!pageTexts.TryGetValue(extracted.Page, out var pageText) || string.IsNullOrWhiteSpace(extracted.Evidence) ||
                !StudyRules.Normalize(pageText).Contains(StudyRules.Normalize(extracted.Evidence), StringComparison.Ordinal))
            {
                rejected++;
                continue;
            }
            Guid? parent = null;
            if (parentName.Length > 0)
                parent = (await topics.Create(job.UserId, new(parentName, null, notice.Id), ct)).Id;
            var topic = await topics.Create(job.UserId, new(name, parent, notice.Id), ct);
            if (!notice.Topics.Any(x => x.TopicId == topic.Id))
                notice.Topics.Add(new NoticeTopic
                {
                    ExamNoticeId = notice.Id,
                    TopicId = topic.Id,
                    Page = extracted.Page,
                    Evidence = extracted.Evidence
                });
        }
        if (notice.Topics.Count == 0)
            throw new AppException(422, rejectedNames > 0
                ? "A IA retornou nomes de temas vazios ou acima de 150 caracteres, e nenhum assunto pôde ser confirmado. Tente analisar novamente."
                : "Não foi possível confirmar assuntos com referências ao PDF. Verifique o cargo e o conteúdo programático.");
        job.Status = rejected > 0 || result.Topics.Length > 300 ? JobStatus.Partial : JobStatus.Completed;
        job.ContestId = notice.Id;
        string? nextStep = null;
        Guid? researchJobId = null;
        if (notice.ResearchAfterAnalysis)
        {
            try { researchJobId = (await RequestContestSearch(job.UserId, notice.Id, ct, true)).Id; }
            catch (AppException error) { nextStep = "Temas salvos. Busca de questões pendente: " + error.Message; }
        }
        job.Result = JsonSerializer.Serialize(new
        {
            noticeId = notice.Id,
            linkedTopics = notice.Topics.Count,
            rejected,
            rejectedNames,
            researchJobId,
            nextStep,
            message = rejected > 0
                ? $"Temas válidos criados ou reutilizados. {rejected} item(ns) rejeitado(s), incluindo {rejectedNames} com nome inválido. Confira a organização em Temas."
                : "Temas criados ou reutilizados automaticamente. Confira a organização em Temas."
        });
    }
    private async Task Search(BackgroundJob job, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<SearchInput>(job.Payload)!;
        var topic = await topics.Require(job.UserId, input.TopicId, ct);
        if (topic.ContestId.HasValue && previousExams is not null)
        {
            await previousExams.Process(job, topic, await RequireContest(job.UserId, topic.ContestId.Value, ct), ct, input.Count, input.Board);
            return;
        }
        var result = await ai.Structured<SourceSearchResult>(
            "Pesquise fontes oficiais de provas anteriores de concursos da banca e assunto informados. Retorne no máximo dez páginas ou PDFs públicos com provas e gabaritos. Não invente URLs nem reproduza questões. A descrição deve dizer o que foi encontrado e se o gabarito foi localizado.",
            new
            {
                topic = topic.Name,
                board = input.Board
            }, AiSchema.Object(("sources", AiSchema.Array(AiSchema.Object(
                ("title", AiSchema.Text), ("url", AiSchema.Text), ("description", AiSchema.Text))))), ct, search: true);
        var sources = result.Sources.Where(x => Uri.TryCreate(x.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            ai.AllowedSourceDomains.Any(d => uri.Host.Equals(d, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase))).Take(10).ToArray();
        job.Result = JsonSerializer.Serialize(new
        {
            sources,
            message = "Fontes localizadas. A importação automática por banca ainda não está disponível; use a importação com gabarito oficial confirmado."
        });
    }
    public async Task<string> Explain(string userId, Guid sessionId, Guid itemId, CancellationToken ct, bool regenerate = false)
    {
        var session = await studies.FindAsync(userId, sessionId, ct) ?? throw new AppException(404, "Sessão não encontrada.");
        if (session.SimulationPlan is not null) throw new AppException(409, "As explicações do simulado ficam disponíveis ao finalizar, na aba Simulados.");
        var item = await studies.FindItemAsync(sessionId, itemId, true, ct)
            ?? throw new AppException(404, "Tentativa não encontrada.");
        if (!item.SelectedAlternativeId.HasValue)
            throw new AppException(409, "Responda antes de solicitar a explicação.");
        if (item.Explanation is not null && !regenerate)
            return item.Explanation;
        var question = QuestionSnapshot.Parse(item.Snapshot);
        var result = await ai.Structured<ExplanationResult>(
            "Explique didaticamente a resposta correta e por que as outras alternativas não se aplicam. Use uma abordagem diferente das explicações anteriores fornecidas no contexto, com outro exemplo breve quando útil. Se houver aparente divergência do gabarito, informe-a sem alterar o gabarito. Não invente referências nem afirme ter verificado legislação sem fonte.",
            new
            {
                question.Statement,
                question.Alternatives,
                question.CorrectAlternativeId,
                item.SelectedAlternativeId,
                preparedExplanation = question.Rationale,
                previousExplanation = item.Explanation
            },
            AiSchema.Object(("explanation", AiSchema.Text)), ct);
        item.Explanation = Guard.Text(result.Explanation, "Explicação", 20000);
        await unitOfWork.SaveChangesAsync(ct);
        return item.Explanation;
    }
    public sealed record ExplanationResult(string Explanation);
}
