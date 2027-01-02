using System.ComponentModel.DataAnnotations;
namespace EstudaConcursos.Controllers.Requests;

public sealed class ImportExamPdfRequest
{
    [Required]
    public IFormFile ExamFile { get; init; } = null!;
    public IFormFile? AnswerKeyFile { get; init; }
    [Required]
    public Guid ContestId { get; init; }
    public Guid? TopicId { get; init; }
    [Required, StringLength(150)]
    public string Board { get; init; } = "";
    [Required, StringLength(300)]
    public string Exam { get; init; } = "";
    [StringLength(300)]
    public string? Role { get; init; }
    public int? Year { get; init; }
    [StringLength(1000)]
    public string? SourceUrl { get; init; }
    public bool OfficialAnswerConfirmed { get; init; }
}
