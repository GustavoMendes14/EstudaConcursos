using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed class TopicService(ITopicRepository repository, IUnitOfWork unitOfWork, INoticeRepository? contests = null)
{
    public async Task<IReadOnlyList<TopicResponse>> List(string userId, CancellationToken ct, Guid? contestId = null)
    {
        await RequireContest(userId, contestId, ct);
        return await repository.ListWithCountsAsync(userId, ct, contestId);
    }
    private async Task RequireContest(string userId, Guid? contestId, CancellationToken ct)
    {
        if (contestId.HasValue && (contests is null || await contests.FindAsync(userId, contestId.Value, ct) is null))
            throw new AppException(404, "Concurso não encontrado.");
    }

    public async Task<Topic> Require(string userId, Guid id, CancellationToken ct) =>
        await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Tema não encontrado.");

    public async Task<Topic> Create(string userId, TopicInput input, CancellationToken ct)
    {
        var name = Guard.Text(input.Name, "Tema");
        await RequireContest(userId, input.ContestId, ct);
        if (input.ParentId.HasValue && (await repository.FindAsync(userId, input.ParentId.Value, ct)) is not { } parent)
            throw new AppException(404, "Tema pai não encontrado.");
        if (input.ParentId.HasValue && (await repository.FindAsync(userId, input.ParentId.Value, ct))?.ContestId != input.ContestId)
            throw new AppException(400, "O tema pai deve pertencer ao mesmo concurso.");
        var normalized = StudyRules.Normalize(name);
        var existing = await repository.FindByNameAsync(userId, input.ParentId, normalized, ct, input.ContestId);
        if (existing is not null)
            return existing;
        var topic = new Topic { UserId = userId, ContestId = input.ContestId, Name = name, ParentId = input.ParentId, NormalizedName = normalized };
        repository.Add(topic);
        await unitOfWork.SaveChangesAsync(ct);
        return topic;
    }
    public async Task<Topic> Update(string userId, Guid id, TopicInput input, CancellationToken ct)
    {
        var topic = await Require(userId, id, ct);
        if (topic.ContestId != input.ContestId)
            throw new AppException(400, "Não é possível mover um tema entre concursos.");
        if (input.ParentId.HasValue)
        {
            var descendants = await Expand(userId, [id], ct, topic.ContestId);
            if (descendants.Contains(input.ParentId.Value))
                throw new AppException(400, "O tema não pode ser filho de si mesmo ou de seus subtemas.");
            if (await repository.FindAsync(userId, input.ParentId.Value, ct) is null)
                throw new AppException(404, "Tema pai não encontrado.");
            if ((await repository.FindAsync(userId, input.ParentId.Value, ct))!.ContestId != topic.ContestId)
                throw new AppException(400, "O tema pai deve pertencer ao mesmo concurso.");
        }
        var name = Guard.Text(input.Name, "Tema");
        var normalized = StudyRules.Normalize(name);
        var duplicate = await repository.FindByNameAsync(userId, input.ParentId, normalized, ct, topic.ContestId);
        if (duplicate is not null && duplicate.Id != id)
            throw new AppException(409, "O registro já existe. Atualize a lista antes de tentar novamente.");
        topic.Name = name;
        topic.NormalizedName = normalized;
        topic.ParentId = input.ParentId;
        await unitOfWork.SaveChangesAsync(ct);
        return topic;
    }
    public async Task<HashSet<Guid>> Expand(string userId, Guid[] ids, CancellationToken ct, Guid? contestId = null)
    {
        await RequireContest(userId, contestId, ct);
        var all = await repository.ListAsync(userId, ct, contestId);
        if (ids.Any(id => !all.Any(t => t.Id == id)))
            throw new AppException(404, "Tema não encontrado.");
        var selected = ids.ToHashSet();
        bool changed;
        do
        {
            changed = false;
            foreach (var topic in all.Where(x => x.ParentId.HasValue && selected.Contains(x.ParentId.Value)))
                changed |= selected.Add(topic.Id);
        } while (changed);
        return selected;
    }
}
