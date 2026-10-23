using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed class StudyService(IStudyRepository repository, IQuestionRepository questions, TopicService topics, IUnitOfWork unitOfWork)
{
    public async Task<StudySession> Start(string userId, StartSessionInput input, CancellationToken ct)
    {
        if (input.Count is < 1 or > 50)
            throw new AppException(400, "Escolha de 1 a 50 questões.");
        var ids = await topics.Expand(userId, input.TopicIds ?? [], ct, input.ContestId);
        var selected = await questions.SelectRandomAsync(userId, ids, input.Origin, input.Count, ct, input.ContestId);
        if (selected.Count == 0)
            throw new AppException(409, "Nenhuma questão disponível para esses filtros. Importe ou gere questões primeiro.");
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
