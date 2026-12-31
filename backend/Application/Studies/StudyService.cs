using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed class StudyService(IStudyRepository repository, IQuestionRepository questions, TopicService topics,
    IUnitOfWork unitOfWork, TimeProvider? clock = null)
{
    private TimeProvider Clock => clock ?? TimeProvider.System;

    public async Task<StudyModeSummaryResponse> Summary(string userId, Guid[]? topicIds, QuestionOrigin? origin,
        CancellationToken ct, Guid? contestId = null)
    {
        if (origin.HasValue && !Enum.IsDefined(origin.Value))
            throw new AppException(400, "Origem das questões inválida.");
        var expanded = await topics.Expand(userId, topicIds ?? [], ct, contestId);
        var candidates = await EvaluateCandidates(userId, expanded, origin, contestId, ct);
        var counts = SpacedRepetitionRules.Summarize(candidates);
        return new(counts.TotalAvailable, counts.Unanswered, counts.WrongAnswers, counts.DueForReview);
    }

    public async Task<StudySession> Start(string userId, StartSessionInput input, CancellationToken ct)
    {
        if (input.Count is < 1 or > 50)
            throw new AppException(400, "Escolha de 1 a 50 questões.");
        if (!Enum.IsDefined(input.Mode))
            throw new AppException(400, "Modo de estudo inválido.");
        if (input.Origin.HasValue && !Enum.IsDefined(input.Origin.Value))
            throw new AppException(400, "Origem das questões inválida.");
        var ids = await topics.Expand(userId, input.TopicIds ?? [], ct, input.ContestId);
        IReadOnlyList<Question> selected;
        if (input.Mode == StudySelectionMode.Random)
        {
            selected = await questions.SelectRandomAsync(userId, ids, input.Origin, input.Count, ct, input.ContestId);
        }
        else
        {
            var candidates = await EvaluateCandidates(userId, ids, input.Origin, input.ContestId, ct);
            var chosenIds = SelectIdsForMode(candidates, input.Mode, input.Count);
            if (chosenIds.Count == 0)
                throw new AppException(409, EmptyMessage(input.Mode));
            var loaded = (await questions.LoadByIdsAsync(userId, chosenIds, ct)).ToDictionary(q => q.Id);
            selected = chosenIds.Where(loaded.ContainsKey).Select(id => loaded[id]).ToArray();
        }
        if (selected.Count == 0)
            throw new AppException(409, EmptyMessage(input.Mode));
        var session = new StudySession { UserId = userId, ContestId = input.ContestId };
        session.Items = selected.Select((question, position) => new StudyItem
        {
            StudySessionId = session.Id,
            QuestionId = question.Id,
            Position = position,
            Snapshot = QuestionSnapshot.From(question).Serialize()
        }).ToList();
        repository.Add(session);
        await unitOfWork.SaveChangesAsync(ct);
        return session;
    }

    private async Task<IReadOnlyList<StudyCandidateStatus>> EvaluateCandidates(string userId,
        IReadOnlyCollection<Guid> topicIds, QuestionOrigin? origin, Guid? contestId, CancellationToken ct)
    {
        var eligibleIds = await questions.ListEligibleIdsAsync(userId, topicIds, origin, ct, contestId);
        if (eligibleIds.Count == 0) return [];
        var attempts = await questions.ListTrainingAttemptsAsync(userId, eligibleIds, ct, contestId);
        var byQuestion = attempts.GroupBy(a => a.QuestionId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<QuestionAttemptFact>)g.Select(a => new QuestionAttemptFact(a.IsCorrect, a.AnsweredAt, a.ItemId)).ToArray());
        var now = Clock.GetUtcNow();
        return eligibleIds.Select(id => new StudyCandidateStatus(
            id,
            SpacedRepetitionRules.Evaluate(byQuestion.TryGetValue(id, out var list) ? list : [], now))).ToArray();
    }

    private static IReadOnlyList<Guid> SelectIdsForMode(IReadOnlyList<StudyCandidateStatus> candidates,
        StudySelectionMode mode, int count)
    {
        var eligible = SpacedRepetitionRules.OrderForMode(candidates, mode);
        if (eligible.Count == 0) return [];
        if (mode == StudySelectionMode.Unanswered)
        {
            var shuffled = eligible.ToArray();
            Random.Shared.Shuffle(shuffled);
            return shuffled.Take(count).ToArray();
        }
        return eligible.Take(count).ToArray();
    }

    private static string EmptyMessage(StudySelectionMode mode) => mode switch
    {
        StudySelectionMode.Unanswered => "Você já respondeu todas as questões disponíveis para esses filtros.",
        StudySelectionMode.WrongAnswers => "Nenhum erro pendente encontrado para esses filtros.",
        StudySelectionMode.SpacedReview => "Nenhuma questão vencida para revisão com esses filtros no momento.",
        _ => "Nenhuma questão disponível para esses filtros. Importe ou gere questões primeiro."
    };
    public async Task<StudySession> Get(string userId, Guid id, CancellationToken ct)
    {
        var session = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Sessão não encontrada.");
        if (session.SimulationPlan is not null) throw new AppException(409, "Abra esta sessão na aba Simulados.");
        return session;
    }

    public async Task<StudyItem> Answer(string userId, Guid sessionId, Guid itemId, Guid choice, CancellationToken ct)
    {
        await Get(userId, sessionId, ct);
        var item = await repository.FindItemAsync(sessionId, itemId, false, ct)
            ?? throw new AppException(404, "Questão não encontrada nesta sessão.");
        if (item.SelectedAlternativeId.HasValue)
            return ExistingAnswer(item, choice);
        bool correct;
        try
        {
            correct = StudyRules.Correct(QuestionSnapshot.Parse(item.Snapshot), choice);
        }
        catch (ArgumentException ex) { throw new AppException(400, ex.Message); }
        var now = DateTimeOffset.UtcNow;
        if (!await repository.TryRecordAnswerAsync(sessionId, itemId, choice, correct, now, ct))
        {
            var saved = await repository.FindItemAsync(sessionId, itemId, false, ct)
                ?? throw new AppException(404, "Questão não encontrada nesta sessão.");
            return ExistingAnswer(saved, choice);
        }
        item.SelectedAlternativeId = choice;
        item.IsCorrect = correct;
        item.AnsweredAt = now;
        return item;
    }
    private static StudyItem ExistingAnswer(StudyItem item, Guid choice)
    {
        if (item.SelectedAlternativeId != choice)
            throw new AppException(409, "Essa tentativa já foi respondida.");
        return item;
    }
    public static StudySessionResponse View(StudySession session) => new(session.Id, session.CreatedAt,
        session.Items.OrderBy(x => x.Position).Select(ItemView).ToArray(), session.ContestId);
    public static StudyItemResponse ItemView(StudyItem item)
    {
        var question = QuestionSnapshot.Parse(item.Snapshot);
        return new(item.Id, item.QuestionId, item.Position, question.Version, question.Statement, question.Origin,
            question.Board, question.Exam, question.Role, question.Year, question.SourceUrl, question.SourceReference,
            question.Alternatives, question.TopicIds, item.SelectedAlternativeId, item.IsCorrect, item.AnsweredAt,
            item.SelectedAlternativeId.HasValue ? item.Explanation : null,
            item.SelectedAlternativeId.HasValue ? question.CorrectAlternativeId : null,
            question.ContestId, item.SelectedAlternativeId.HasValue ? question.AnswerSourceUrl : null,
            item.SelectedAlternativeId.HasValue ? question.Rationale : null);
    }
}
