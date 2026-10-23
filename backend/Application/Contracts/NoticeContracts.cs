namespace EstudaConcursos.Application;

public sealed record NoticeTopicResponse(Guid TopicId, int Page, string Evidence, string Name = "");
public sealed record NoticeResponse(Guid Id, string Title, string FileName, string Board, string Role,
    DateTimeOffset CreatedAt, IReadOnlyList<NoticeTopicResponse> Topics, string SourceDomains = "", bool ResearchAfterAnalysis = true);
public sealed record ContestSettingsInput(string Board, string SourceDomains, bool ResearchAfterAnalysis = true);
public sealed record NoticeDownload(Stream Content, string FileName);
public sealed record PdfPageText(int Page, string Text);
