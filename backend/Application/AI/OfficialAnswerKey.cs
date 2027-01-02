using System.Globalization;
using System.Text.RegularExpressions;
using EstudaConcursos.Domain;

namespace EstudaConcursos.Application;

// Only explicit number/answer pairs or aligned rows are evidence. Never solve a question here.
public static class OfficialAnswerKey
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    public static bool Matches(FoundExamQuestion question, string proofText, string answerText)
    {
        if (question.CorrectIndex is < 0 or > 5 || question.Number < 1 || string.IsNullOrWhiteSpace(question.Booklet)) return false;
        var lines = answerText.Replace("\r", "").Split('\n').Select(StudyRules.Normalize).Where(l => l.Length > 0).ToArray();
        if (!string.IsNullOrWhiteSpace(question.AnswerSection))
        {
            var heading = StudyRules.Normalize(question.AnswerSection);
            var matches = lines.Select((line, index) => (line, index)).Where(x => x.line == heading).ToArray();
            if (matches.Length != 1 || !IsHeading(heading)) return false;
            var headingWithoutType = Regex.Replace(heading, @"\s*[-–:]?\s*\bTIPO\s+\d+\b.*$", "", RegexOptions.CultureInvariant, Timeout).Trim();
            var identity = Regex.Replace(headingWithoutType, @"^CARGO\s*:\s*", "", RegexOptions.CultureInvariant, Timeout);
            identity = Regex.Replace(identity, @"^(?:(?:OPCAO|PROVA|CADERNO)\s+[A-Z0-9]+\s*[-–:]\s*|\d{2,4}\s*[-–:]\s*)", "", RegexOptions.CultureInvariant, Timeout).Trim();
            var normalizedBooklet = StudyRules.Normalize(question.Booklet);
            if (identity != normalizedBooklet && headingWithoutType != normalizedBooklet) return false;
            var proof = StudyRules.Normalize(proofText[..Math.Min(proofText.Length, 2000)]);
            var types = Regex.Matches(heading, @"\bTIPO\s+\d+\b", RegexOptions.CultureInvariant, Timeout);
            var proofTypes = Regex.Matches(proof, @"\bTIPO\s+\d+\b", RegexOptions.CultureInvariant, Timeout)
                .Select(m => m.Value).Distinct().ToArray();
            if (proofTypes.Length > 0 && (types.Count != 1 || proofTypes.Length != 1 || types[0].Value != proofTypes[0])) return false;
            foreach (Match type in types)
                if (!Regex.IsMatch(proof, @"\b" + Regex.Escape(type.Value) + @"\b", RegexOptions.CultureInvariant, Timeout)) return false;
            foreach (var shift in new[] { "MANHA", "TARDE", "NOITE" })
                if (Regex.IsMatch(heading, @"\b" + shift + @"\b", RegexOptions.CultureInvariant, Timeout) &&
                    !Regex.IsMatch(proof, @"\b" + shift + @"\b", RegexOptions.CultureInvariant, Timeout)) return false;
            var start = matches[0].index + 1;
            var end = Array.FindIndex(lines, start, IsHeading);
            lines = lines[start..(end < 0 ? lines.Length : end)];
        }
        var answers = new List<string>();
        var changedKey = StudyRules.Normalize(answerText).Contains("GABARITO ALTERADO");
        for (var i = 0; i < lines.Length; i++)
        {
            var numbers = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (numbers.Length > 1 && numbers.All(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 1 and <= 5000))
            {
                var keys = i + 1 < lines.Length ? lines[i + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
                var values = numbers.Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                var contiguous = values.Skip(1).Select((n, index) => n == values[index] + 1).All(x => x);
                if (keys.Length != numbers.Length || !keys.All(k => IsKey(k, changedKey)) || !contiguous)
                {
                    if (values.Contains(question.Number)) return false;
                    continue;
                }
                for (var j = 0; j < values.Length; j++)
                    if (values[j] == question.Number) answers.Add(keys[j].TrimEnd('*'));
                i++; // Do not reinterpret the last number/first letter of a table as a pair.
                continue;
            }
            var pairs = Regex.Matches(lines[i], @"(?<!\d)0*" + question.Number +
                @"\s*[-–.:)]?\s*([A-F]\*?|ANULAD[AO]|[X*])(?=\s|$|[;,.])", RegexOptions.CultureInvariant, Timeout);
            foreach (Match pair in pairs)
            {
                var key = pair.Groups[1].Value;
                if (!IsKey(key, changedKey)) return false;
                answers.Add(key.TrimEnd('*'));
            }
        }
        return answers.Count == 1 && answers[0] == "ABCDEF"[question.CorrectIndex].ToString();
    }
    private static bool IsHeading(string line) => Regex.IsMatch(line,
        @"^(?:CARGO\s*:|.+\bTIPO\s+\d+\b|\d{2,4}\s*[-–:]\s*(?!(?:[A-F]\*?|ANULAD[AO]\*?|X|\*)(?:\s|$|[;,.]))[A-Z]{2,}|(?:OPCAO|PROVA|CADERNO)\s+[A-Z0-9]+\s*[-–:]\s*(?!(?:[A-F]\*?|ANULAD[AO]\*?|X|\*)(?:\s|$|[;,.]))\S+)",
        RegexOptions.CultureInvariant, Timeout);
    private static bool IsKey(string value, bool changedKey) => Regex.IsMatch(value,
        changedKey ? @"^(?:[A-F]\*?|ANULAD[AO]|X|\*)$" : @"^(?:[A-F]|ANULAD[AO]|X|\*)$", RegexOptions.CultureInvariant, Timeout);
}
