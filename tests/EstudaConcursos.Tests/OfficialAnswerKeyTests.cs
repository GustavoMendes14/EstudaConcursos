using EstudaConcursos.Application;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class OfficialAnswerKeyTests
{
    private const string Booklet = "Analista de Tecnologia";
    private static FoundExamQuestion Question(int number = 1, int correct = 2, string section = "") => new(
        "Enunciado de teste sobre programação.", ["Resposta A", "Resposta B", "Resposta C", "Resposta D"], correct,
        number, Booklet, "FGV", "Concurso de teste", Booklet, 2025,
        "https://example.org/proof.pdf", "https://example.org/answers.pdf", section);
    private const string Proof = "FGV CONHECIMENTO\n" + Booklet + "\nTIPO 1 – BRANCA\nMANHÃ\nEnunciado de teste sobre programação. Resposta A Resposta B Resposta C Resposta D";
    private const string Horizontal = """
        GABARITO DEFINITIVO
        Analista de Tecnologia - TIPO 1 (Manhã)
        1 2 3 4
        C B * A
        Analista de Tecnologia - TIPO 2 (Manhã)
        1 2 3 4
        B C A D
        Analista de Tecnologia - TIPO 1 (Tarde)
        1 2 3 4
        A D C B
        """;
    [Fact]
    public void AQuestionCannotBeAssignedToAKnownBoardWithoutEvidenceInTheProof()
    {
        var q = Question(section: "Analista de Tecnologia - TIPO 1 (Manhã)");
        Assert.False(PreviousExamSearch.Verified(q, "FGV", Proof.Replace("FGV CONHECIMENTO", "OUTRA BANCA"), Horizontal));
    }
    [Fact]
    public void HorizontalAnswerRowsAreMatchedToTheExplicitBookletAndShift()
    {
        var q = Question(section: "Analista de Tecnologia - TIPO 1 (Manhã)");
        Assert.True(PreviousExamSearch.Verified(q, "FGV", Proof, Horizontal));
        Assert.False(PreviousExamSearch.Verified(q with { CorrectIndex = 1 }, "FGV", Proof, Horizontal));
        Assert.False(PreviousExamSearch.Verified(q with { Number = 3 }, "FGV", Proof, Horizontal));
        Assert.False(PreviousExamSearch.Verified(q with { AnswerSection = "" }, "FGV", Proof, Horizontal));
        Assert.False(PreviousExamSearch.Verified(q with { AnswerSection = "Analista de Tecnologia - TIPO 2 (Manhã)", CorrectIndex = 1 }, "FGV", Proof, Horizontal));
        Assert.False(PreviousExamSearch.Verified(q with { AnswerSection = "Analista de Tecnologia - TIPO 1 (Tarde)", CorrectIndex = 0 }, "FGV", Proof, Horizontal));
    }
    [Theory]
    [InlineData("C B A")]
    [InlineData("C B A D A")]
    [InlineData("C B ? D")]
    public void MisalignedOrUnknownTableValuesAreNotEvidence(string keys) =>
        Assert.False(PreviousExamSearch.Verified(Question(), "FGV", Proof, Booklet + "\nGABARITO DEFINITIVO\n1 2 3 4\n" + keys));
    [Fact]
    public void TablesCannotBeReinterpretedAsTheLastNumberAndFirstAnswer()
    {
        var answers = Booklet + "\nGABARITO DEFINITIVO\n1 2 3 4\nC B A D";
        Assert.True(PreviousExamSearch.Verified(Question(4, 3), "FGV", Proof, answers));
        Assert.False(PreviousExamSearch.Verified(Question(4, 2), "FGV", Proof, answers));
        Assert.False(PreviousExamSearch.Verified(Question(), "FGV", Proof, answers + "\n1 C"));
    }
    [Fact]
    public void SectionsMustBeUniqueObservedHeadingsOfTheSameBooklet()
    {
        var q = Question(section: "Analista de Tecnologia - TIPO 1 (Manhã)");
        Assert.False(PreviousExamSearch.Verified(q, "FGV", Proof, Horizontal + "\nAnalista de Tecnologia - TIPO 1 (Manhã)\n1 C"));
        Assert.False(PreviousExamSearch.Verified(q with { AnswerSection = "1 2 3 4" }, "FGV", Proof, Horizontal));
        Assert.False(PreviousExamSearch.Verified(q with { Booklet = "Analista" }, "FGV", Proof, Horizontal));
        Assert.False(PreviousExamSearch.Verified(q with { AnswerSection = "Cargo: Outro analista" }, "FGV", Proof,
            Horizontal + "\nCargo: Outro analista\n1 C"));
        Assert.False(PreviousExamSearch.Verified(q, "FGV", Proof, Horizontal.Replace("DEFINITIVO", "PRELIMINAR")));
    }
    [Fact]
    public void CargoSectionsSupportInterleavedPairsAndExplicitlyMarkedCorrections()
    {
        var q = Question(4, 2, "CARGO: Analista de Tecnologia");
        const string key = """
            GABARITO DEFINITIVO
            CARGO: Analista de Tecnologia
            QUESTÃO GABARITO QUESTÃO GABARITO
            1 C 11 A
            4 C* 14 B
            * Gabarito alterado
            CARGO: Técnico de Laboratório
            1 A 11 C
            4 B 14 A
            """;
        var proof = Proof.Replace("TIPO 1 – BRANCA", "");
        Assert.True(PreviousExamSearch.Verified(q, "FGV", proof, key));
        Assert.False(PreviousExamSearch.Verified(q with { AnswerSection = "" }, "FGV", proof, key));
        Assert.False(PreviousExamSearch.Verified(q, "FGV", proof, key.Replace("* Gabarito alterado", "")));
        Assert.False(PreviousExamSearch.Verified(q, "FGV", proof, key.Replace("4 C*", "4 ANULADA")));
    }

    [Fact]
    public void NumberedAndPrefixedMultiCargoHeadingsMatchWithoutConfusingAnswerLines()
    {
        const string vunespKey = """
            GABARITO OFICIAL
            001 - Guarda Civil Municipal
            01 - C
            02 - B
            10 - ANULADA
            002 - Agente Administrativo
            01 - A
            02 - D
            10 - B
            """;
        var proof = "VUNESP\nGuarda Civil Municipal\nQuestão 01...";
        var gcm = new FoundExamQuestion(
            "Enunciado de Guarda Civil Municipal.", ["A", "B", "C", "D"], 2,
            1, "Guarda Civil Municipal", "VUNESP", "Prefeitura", "Guarda Civil Municipal", 2025,
            "", "", "001 - Guarda Civil Municipal");

        Assert.True(OfficialAnswerKey.Matches(gcm, proof, vunespKey));
        Assert.True(OfficialAnswerKey.Matches(gcm with { Booklet = "001 - Guarda Civil Municipal" }, proof, vunespKey));
        Assert.False(OfficialAnswerKey.Matches(gcm with { AnswerSection = "" }, proof, vunespKey));
        Assert.False(OfficialAnswerKey.Matches(gcm with { Number = 10, CorrectIndex = 0 }, proof, vunespKey));
        Assert.False(OfficialAnswerKey.Matches(gcm with { AnswerSection = "01 - C", Booklet = "C" }, proof, vunespKey));
        Assert.False(OfficialAnswerKey.Matches(gcm with { AnswerSection = "10 - ANULADA", Booklet = "ANULADA" }, proof, vunespKey));
        Assert.False(OfficialAnswerKey.Matches(gcm with { AnswerSection = "002 - Agente Administrativo", CorrectIndex = 0 }, proof, vunespKey));

        const string prefixedKey = """
            GABARITO OFICIAL
            OPÇÃO 001 - Analista de Tecnologia
            1 C 2 B
            CADERNO A - Analista de Tecnologia
            1 A 2 D
            """;
        var opQuestion = Question(1, 2, "OPÇÃO 001 - Analista de Tecnologia");
        Assert.True(OfficialAnswerKey.Matches(opQuestion, Proof.Replace("TIPO 1 – BRANCA", ""), prefixedKey));
        var cadernoQuestion = Question(1, 0, "CADERNO A - Analista de Tecnologia");
        Assert.True(OfficialAnswerKey.Matches(cadernoQuestion, Proof.Replace("TIPO 1 – BRANCA", ""), prefixedKey));
    }
}
