using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class QuestionPromptContextTests
{
    [Fact]
    public void CompactContextPreservesRoleHeadersAndMatchingEvidenceWithinExplicitBudgets()
    {
        var topic = Guid.NewGuid();
        const string evidence = "Direitos fundamentais e garantias individuais";
        var page = string.Concat(Enumerable.Repeat("Informação de inscrição fora do programa. 📘 ", 400)) +
            "\nCARGO: GUARDA MUNICIPAL — CONTEÚDO PROGRAMÁTICO\n" +
            string.Concat(Enumerable.Repeat("Outro trecho do documento. ", 100)) +
            "Direitos   fundamentais e\ngarantias individuais.\n" + new string('x', 15000);
        var source = new QuestionGenerationContext(topic, Guid.NewGuid(), "Concurso de teste", "Guarda Municipal", evidence,
            ["Direito Constitucional", evidence], "Direito Constitucional", "VUNESP",
            Enumerable.Range(0, 20).Select(_ => new GenerationSyllabusExcerpt(topic, evidence, 3, evidence + ". " + new string('y', 600))).ToArray(),
            [new PdfPageText(3, page)]);
        // Evidence itself is independently verified before the prompt is compacted.
        source = source with { Syllabus = source.Syllabus.Select(s => s with { Evidence = evidence }).ToArray() };
        var compact = QuestionPromptContext.Compact(source);
        Assert.True(compact.ContextLimited); Assert.Equal(1, compact.PromptContextVersion);
        Assert.Equal(source.SelectedRole, compact.SelectedRole); Assert.Equal(source.TopicPath, compact.TopicPath);
        Assert.True(compact.Syllabus.Sum(s => s.Evidence.Length) <= 2500);
        Assert.True(compact.Pages.Sum(p => p.Text.Length) <= 4000);
        Assert.Contains("GUARDA MUNICIPAL", compact.Pages.Single().Text);
        Assert.Contains("garantias individuais", compact.Pages.Single().Text);
        Assert.True(AiPayload.Serialize(compact).Length < AiPayload.Serialize(source).Length / 2);
        Assert.Same(compact, QuestionPromptContext.Compact(compact));
    }

    [Fact]
    public void PriorQuestionExamplesAreBoundedAndDoNotCarryAnswers()
    {
        var topic = Guid.NewGuid();
        var scope = new QuestionGenerationContext(topic, null, "", "Cargo", "Tema", ["Tema"], "Tema", "VUNESP", [], []);
        var references = Enumerable.Range(0, 100).Select(i => new QuestionGenerationReference(Guid.NewGuid(),
            "Questão " + i + new string('a', 1500), [new string('b', 500), new string('c', 500)], [topic])).ToArray();
        var previous = QuestionNovelty.Context(references, scope);
        Assert.NotEmpty(previous);
        Assert.True(previous.Sum(p => p.Statement.Length + p.Alternatives.Sum(a => a.Length)) <= 6000);
        Assert.DoesNotContain("Correct", AiPayload.Serialize(previous));
    }

    [Fact]
    public void ModelInputPreservesAccentsAndOriginalPropertyNames()
    {
        var text = AiPayload.Serialize(new { SelectedRole = "Guarda Municipal", Topic = "Questão de legislação" });
        Assert.Contains("Questão de legislação", text); Assert.Contains("SelectedRole", text);
        Assert.DoesNotContain("\\u00", text);
    }
}
