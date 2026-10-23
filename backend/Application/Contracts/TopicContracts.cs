namespace EstudaConcursos.Application;

public sealed record TopicInput(string Name, Guid? ParentId, Guid? ContestId = null);
public sealed record TopicResponse(Guid Id, string Name, Guid? ParentId, int QuestionCount, Guid? ContestId = null);

public sealed record TopicDetailsResponse(Guid Id, string Name, Guid? ParentId, Guid? ContestId = null);
