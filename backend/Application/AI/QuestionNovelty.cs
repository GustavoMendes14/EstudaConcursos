using System.Security.Cryptography;
using System.Text;
using EstudaConcursos.Domain;

namespace EstudaConcursos.Application;

public sealed record QuestionGenerationReference(Guid Id, string Statement, string[] Alternatives, Guid[] TopicIds);
public sealed record PreviousGeneratedQuestion(string Statement, string[] Alternatives);

public static class QuestionNovelty
{
    public static string StatementKey(string statement) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(StudyRules.Normalize(statement))));

    public static PreviousGeneratedQuestion[] Context(IReadOnlyList<QuestionGenerationReference> references, QuestionGenerationContext scope)
    {
        var relevant = scope.Syllabus.Select(s => s.TopicId).Append(scope.TopicId).ToHashSet();
        var output = new List<PreviousGeneratedQuestion>();
        var size = 0;
        foreach (var reference in references.OrderByDescending(q => q.TopicIds.Any(relevant.Contains)))
        {
            var item = new PreviousGeneratedQuestion(reference.Statement[..Math.Min(reference.Statement.Length, 2000)],
                reference.Alternatives.Select(a => a[..Math.Min(a.Length, 800)]).ToArray());
            var length = item.Statement.Length + item.Alternatives.Sum(a => a.Length);
            if (size + length > 6000) continue;
            size += length;
            output.Add(item);
        }
        return output.ToArray();
    }
}
