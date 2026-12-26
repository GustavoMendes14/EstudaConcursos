using EstudaConcursos.Domain;
using System.Text.RegularExpressions;

namespace EstudaConcursos.Application;

public static class ExamBoardRules
{
    public static string Canonicalize(string board)
    {
        var name = StudyRules.Normalize(string.Concat(board.Select(c => char.IsLetterOrDigit(c) ? c : ' ')));
        return name switch
        {
            "VUNESP" or "FUNDACAO VUNESP" => "VUNESP",
            "FGV" or "FGV CONHECIMENTO" or "FUNDACAO GETULIO VARGAS" => "FGV",
            "FCC" or "FUNDACAO CARLOS CHAGAS" => "FCC",
            "CEBRASPE" or "CENTRO BRASILEIRO DE PESQUISA EM AVALIACAO E SELECAO E DE PROMOCAO DE EVENTOS" => "CEBRASPE",
            _ => name
        };
    }

    public static bool Matches(string actual, string expected) => Canonicalize(actual) == Canonicalize(expected);

    public static bool HasDocumentEvidence(string text, string board)
    {
        var aliases = Canonicalize(board) switch {
            "VUNESP" => new[] { "VUNESP" },
            "FGV" => ["FGV", "FUNDACAO GETULIO VARGAS"],
            "FCC" => ["FCC", "FUNDACAO CARLOS CHAGAS"],
            "CEBRASPE" => ["CEBRASPE"],
            _ => []
        };
        var normalized = StudyRules.Normalize(text);
        return aliases.Length == 0 || aliases.Any(alias => Regex.IsMatch(normalized, @"\b" + alias + @"\b",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
    }

    public static string[] DefaultDomains(string board) => Canonicalize(board) switch
    {
        "VUNESP" => ["vunesp.com.br", "gov.br", "jus.br", "edu.br"],
        "FGV" => ["conhecimento.fgv.br", "gov.br", "jus.br", "edu.br"],
        "FCC" => ["concursosfcc.com.br", "gov.br", "jus.br", "edu.br"],
        "CEBRASPE" => ["cebraspe.org.br", "gov.br", "jus.br", "edu.br"],
        _ => []
    };

    public static string Resolve(string? filter, string fallback)
    {
        var value = Guard.Text(string.IsNullOrWhiteSpace(filter) ? fallback : filter, "Banca da busca", 150);
        var canonical = Canonicalize(value);
        return DefaultDomains(canonical).Length > 0 ? canonical : value;
    }
}
