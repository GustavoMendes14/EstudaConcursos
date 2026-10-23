using System.Globalization;
using System.Text;
namespace EstudaConcursos.Domain;

public static class StudyRules
{
    public static bool Correct(QuestionSnapshot question, Guid choice)
    {
        if (!question.Alternatives.Any(x => x.Id == choice))
            throw new ArgumentException("A alternativa não pertence à questão.");
        return question.CorrectAlternativeId == choice;
    }
    public static string Normalize(string value)
    {
        var text = new string(value.Trim().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }
}
