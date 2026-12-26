using System.ComponentModel.DataAnnotations;
namespace EstudaConcursos.Controllers.Requests;

public sealed class NoticeUploadRequest
{
    [StringLength(300)]
    public string? Title { get; init; }
    public bool ResearchAfterAnalysis { get; init; } = true;
    [StringLength(2600)]
    public string? SourceDomains { get; init; }
    [Required]
    public IFormFile File { get; init; } = null!;
    [StringLength(300)]
    public string? Role
    {
        get; init;
    }
}
