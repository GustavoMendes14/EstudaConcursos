namespace EstudaConcursos.Application;

public sealed record RegisterInput(string DisplayName, string Email, string? Password);
public sealed record LoginInput(string Email, string? Password);
public sealed record UserResponse(string Id, string DisplayName, string? Email);
