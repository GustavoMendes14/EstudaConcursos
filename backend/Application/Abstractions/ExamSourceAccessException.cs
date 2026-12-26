namespace EstudaConcursos.Application.Abstractions;

public sealed class ExamSourceAccessException(string code, int? httpStatus, string message)
    : AppException(422, message)
{
    public string Code { get; } = code;
    public int? HttpStatus { get; } = httpStatus;
}
