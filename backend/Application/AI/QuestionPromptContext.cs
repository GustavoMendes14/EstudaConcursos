using System.Globalization;
using System.Text;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;

namespace EstudaConcursos.Application;

public static class QuestionPromptContext
{
    public static QuestionGenerationContext Compact(QuestionGenerationContext source)
    {
        if (source.PromptContextVersion == 1) return source;
        var excerpts = new List<GenerationSyllabusExcerpt>();
        var excerptBudget = 2500;
        foreach (var item in source.Syllabus.OrderByDescending(e => e.TopicId == source.TopicId))
        {
            if (excerptBudget <= 0) break;
            var text = item.Evidence[..Math.Min(item.Evidence.Length, Math.Min(700, excerptBudget))];
            excerpts.Add(item with { Evidence = text }); excerptBudget -= text.Length;
        }
        var pages = new List<PdfPageText>();
        if (source.Pages.Sum(p => p.Text.Length) <= 4000) pages.AddRange(source.Pages);
        else
        {
            var windows = new Dictionary<int, List<(int Start, int End)>>();
            foreach (var page in source.Pages)
            {
                var (normalized, map) = Index(page.Text);
                void AddWindow(string value, int radius, int maximum)
                {
                    var needle = StudyRules.Normalize(value);
                    if (needle.Length == 0) return;
                    var position = normalized.IndexOf(needle, StringComparison.Ordinal);
                    if (position < 0) return;
                    var start = Math.Max(0, map[position] - radius);
                    var end = Math.Min(page.Text.Length, map[Math.Min(map.Length - 1, position + needle.Length - 1)] + 1 + radius);
                    end = Math.Min(end, start + maximum);
                    if (!windows.TryGetValue(page.Page, out var ranges)) windows[page.Page] = ranges = [];
                    ranges.Add((start, end));
                }
                AddWindow(source.SelectedRole, 150, 500);
                AddWindow("TODOS OS CARGOS", 150, 500);
                foreach (var excerpt in excerpts.Where(e => e.Page == page.Page)) AddWindow(excerpt.Evidence, 160, 1000);
            }
            var budget = 4000;
            foreach (var page in source.Pages)
            {
                if (budget <= 0) break;
                if (!windows.TryGetValue(page.Page, out var ranges)) continue;
                var merged = new List<(int Start, int End)>();
                foreach (var range in ranges.OrderBy(r => r.Start))
                {
                    if (merged.Count > 0 && range.Start <= merged[^1].End)
                        merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
                    else merged.Add(range);
                }
                var text = string.Join("\n[…]\n", merged.Select(r => page.Text[r.Start..r.End]));
                text = text[..Math.Min(text.Length, budget)]; budget -= text.Length;
                pages.Add(new(page.Page, text));
            }
        }
        return source with { Syllabus = excerpts.ToArray(), Pages = pages.ToArray(), PromptContextVersion = 1,
            ContextLimited = source.ContextLimited || excerpts.Sum(e => e.Evidence.Length) < source.Syllabus.Sum(e => e.Evidence.Length) ||
                pages.Sum(p => p.Text.Length) < source.Pages.Sum(p => p.Text.Length) };
    }

    private static (string Text, int[] Map) Index(string text)
    {
        var output = new StringBuilder(); var map = new List<int>();
        var i = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                if (output.Length > 0 && output[^1] != ' ') { output.Append(' '); map.Add(i); }
                i += rune.Utf16SequenceLength;
                continue;
            }
            var offset = 0;
            foreach (var c in rune.ToString().Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                { output.Append(char.ToUpperInvariant(c)); map.Add(i + Math.Min(offset++, rune.Utf16SequenceLength - 1)); }
            i += rune.Utf16SequenceLength;
        }
        return (output.ToString(), map.ToArray());
    }
}
