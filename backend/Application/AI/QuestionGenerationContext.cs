using EstudaConcursos.Application.Abstractions;

namespace EstudaConcursos.Application;

public sealed record GenerationSyllabusExcerpt(Guid TopicId, string Topic, int Page, string Evidence);
public sealed record QuestionGenerationContext(Guid TopicId, Guid? ContestId, string ContestTitle,
    string SelectedRole, string Topic, string[] TopicPath, string Discipline, string BoardStyle,
    GenerationSyllabusExcerpt[] Syllabus, PdfPageText[] Pages, bool ContextLimited = false, int PromptContextVersion = 0);
