using System.Security.Cryptography;
using System.Text;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed class QuestionService(IQuestionRepository repository, ITopicRepository topics, IUnitOfWork unitOfWork,
    TopicService? topicService = null, INoticeRepository? notices = null)
{
    public Task<IReadOnlyList<QuestionGenerationReference>> GenerationReferences(string userId, Guid? contestId, CancellationToken ct) =>
        repository.GenerationReferencesAsync(userId, contestId, ct);
    public Task LockGenerationPublication(string userId, CancellationToken ct) => repository.LockGenerationPublicationAsync(userId, ct);
    public Task<IReadOnlyCollection<string>> GenerationStatementKeys(string userId, Guid? contestId, CancellationToken ct) =>
        repository.GenerationStatementKeysAsync(userId, contestId, ct);
    public Task<PageResponse<QuestionSummary>> List(string userId, int? page, CancellationToken ct, Guid? contestId = null) =>
        List(userId, new QuestionListFilter(page, contestId), ct);

    public async Task<PageResponse<QuestionSummary>> List(string userId, QuestionListFilter filter, CancellationToken ct)
    {
        await RequireContest(userId, filter.ContestId, ct);
        if (filter.Origin.HasValue && !Enum.IsDefined(filter.Origin.Value))
            throw new AppException(400, "Origem das questões inválida.");
        bool? available = (filter.Status?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "all" => null,
            "available" => true,
            "review" => false,
            _ => throw new AppException(400, "Status inválido. Use all, available ou review.")
        };
        var query = filter.Query?.Trim();
        if (query is { Length: > 200 })
            throw new AppException(400, "Busca muito longa (máximo de 200 caracteres).");
        var board = filter.Board?.Trim();
        if (board is { Length: > 150 })
            throw new AppException(400, "Filtro de banca muito longo (máximo de 150 caracteres).");
        IReadOnlyCollection<Guid>? expandedTopicIds = null;
        if (filter.TopicId.HasValue)
        {
            if (topicService is not null)
                expandedTopicIds = await topicService.Expand(userId, [filter.TopicId.Value], ct, filter.ContestId);
            else
            {
                var found = await topics.FindAsync(userId, filter.TopicId.Value, ct);
                if (found is null || found.ContestId != filter.ContestId)
                    throw new AppException(404, "Tema não encontrado.");
                expandedTopicIds = [found.Id];
            }
        }
        return await repository.ListAsync(
            userId, Math.Clamp(filter.Page ?? 1, 1, 100000), ct, filter.ContestId,
            expandedTopicIds, filter.Origin, available, query, board);
    }

    public async Task<QuestionBankSummaryResponse> Summary(string userId, Guid? contestId, CancellationToken ct)
    {
        await RequireContest(userId, contestId, ct);
        return await repository.GetSummaryAsync(userId, ct, contestId);
    }

    private async Task RequireContest(string userId, Guid? contestId, CancellationToken ct)
    {
        if (contestId.HasValue && notices is not null && await notices.FindAsync(userId, contestId.Value, ct) is null)
            throw new AppException(404, "Concurso não encontrado.");
    }

    public async Task<Question> Import(string userId, ImportQuestionInput input, CancellationToken ct)
    {
        if (!input.OfficialAnswerConfirmed)
            throw new AppException(400, "Confirme o gabarito na fonte oficial antes de importar.");
        var source = Guard.HttpUrl(input.SourceUrl);
        Guard.Text(input.Board, "Banca");
        Guard.Text(input.Exam, "Concurso");
        Guard.Text(input.SourceReference, "Referência da questão", 300);
        if (input.Year is < 1900 || input.Year > DateTime.UtcNow.Year)
            throw new AppException(400, "Ano inválido.");
        return await Save(userId, input.Statement, input.Alternatives, input.CorrectIndex, input.TopicIds,
            QuestionOrigin.PreviousExam, input.Board, input.Exam, input.Role, input.Year, source,
            input.SourceReference, null, null, ct, input.ContestId);
    }
    public async Task<Question> Save(string userId, string statement, string[] alternatives, int correctIndex,
        Guid[] topicIds, QuestionOrigin origin, string board, string exam, string role, int? year,
        string? sourceUrl, string? sourceReference, string? model, string? rationale, CancellationToken ct, Guid? contestId = null, string? answerSourceUrl = null, bool commit = true)
    {
        statement = Guard.Text(statement, "Enunciado", 20000, 10);
        if (alternatives is null || alternatives.Length is < 2 or > 6 || correctIndex < 0 || correctIndex >= alternatives.Length)
            throw new AppException(400, "Informe entre duas e seis alternativas e um gabarito válido.");
        var options = alternatives.Select(x => Guard.Text(x, "Alternativa", 5000)).ToArray();
        if (options.Select(StudyRules.Normalize).Distinct().Count() != options.Length)
            throw new AppException(400, "As alternativas devem ser diferentes.");
        if (topicIds is null)
            throw new AppException(400, "Selecione temas válidos.");
        var ids = topicIds.Distinct().ToArray();
        if (ids.Length == 0 || await topics.CountOwnedAsync(userId, ids, ct) != ids.Length)
            throw new AppException(400, "Selecione temas válidos da sua conta.");
        var ownedTopics = new List<Topic>();
        foreach (var id in ids) ownedTopics.Add((await topics.FindAsync(userId, id, ct))!);
        contestId ??= ownedTopics[0].ContestId;
        if (ownedTopics.Any(t => t.ContestId != contestId))
            throw new AppException(400, "Todas as questões e temas devem pertencer ao mesmo concurso.");
        board = board.Trim();
        exam = exam.Trim();
        role = role.Trim();
        if (board.Length > 150 || exam.Length > 300 || role.Length > 300)
            throw new AppException(400, "Metadados muito longos.");
        var content = string.Join('|', StudyRules.Normalize(statement), string.Join('|', options.Select(StudyRules.Normalize)));
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        var existing = await repository.FindByFingerprintAsync(userId, fingerprint, ct, contestId);
        if (existing is not null)
        {
            if (existing.Origin != origin) throw new AppException(409, "Uma questão idêntica já existe com outra origem neste concurso.");
            if (origin == QuestionOrigin.PreviousExam && !ExamBoardRules.Matches(existing.Board, board))
                throw new AppException(409, "Uma questão idêntica já existe com outra banca neste concurso. Confira a fonte antes de reutilizá-la.");
            if (existing.Alternatives.Single(x => x.Id == existing.CorrectAlternativeId).Position != correctIndex)
                throw new AppException(409, "Uma questão idêntica possui gabarito divergente. Confira a fonte antes de reutilizá-la.");
            foreach (var id in ids.Where(id => existing.Topics.All(t => t.TopicId != id)))
                existing.Topics.Add(new QuestionTopic { QuestionId = existing.Id, TopicId = id });
            if (commit) await unitOfWork.SaveChangesAsync(ct);
            return existing;
        }
        var question = new Question
        {
            UserId = userId,
            ContestId = contestId,
            AnswerSourceUrl = answerSourceUrl,
            Statement = statement,
            Origin = origin,
            Board = board,
            Exam = exam,
            Role = role,
            Year = year,
            SourceUrl = sourceUrl,
            SourceReference = sourceReference,
            Fingerprint = fingerprint,
            Model = model,
            Rationale = rationale
        };
        question.Alternatives = options.Select((text, i) => new Alternative { QuestionId = question.Id, Position = i, Text = text }).ToList();
        question.CorrectAlternativeId = question.Alternatives[correctIndex].Id;
        question.Topics = ids.Select(id => new QuestionTopic { QuestionId = question.Id, TopicId = id }).ToList();
        repository.Add(question);
        if (commit) await unitOfWork.SaveChangesAsync(ct);
        return question;
    }
    public async Task Report(string userId, Guid id, ReportInput input, CancellationToken ct)
    {
        var question = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Questão não encontrada.");
        repository.AddReport(new QuestionReport { UserId = userId, QuestionId = id, Reason = Guard.Text(input.Reason, "Motivo", 2000, 5) });
        question.Available = false;
        await unitOfWork.SaveChangesAsync(ct);
    }
}
