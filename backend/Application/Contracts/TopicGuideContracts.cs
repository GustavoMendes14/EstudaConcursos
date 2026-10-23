namespace EstudaConcursos.Application;

public sealed record TopicGuideInput(Guid TopicId);
public sealed record TopicGuideBatchInput(Guid ContestId);
public sealed record GuideSection(string Title, string Explanation, string Example);
public sealed record GuideResource(string Title, string Url, string Description);
public sealed record TopicGuideContent(string Overview, GuideSection[] Sections, string[] KeyPoints,
    string[] CommonMistakes, GuideResource[] Resources);
public sealed record TopicGuideResult(Guid TopicId, string TopicName, TopicGuideContent Guide, string Model,
    string PromptVersion, string Message);
public sealed record TopicGuideResponse(Guid Id, Guid TopicId, string TopicName, DateTimeOffset CreatedAt,
    string Model, string PromptVersion, TopicGuideContent Content);
