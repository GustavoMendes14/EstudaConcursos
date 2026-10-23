namespace EstudaConcursos.Application.Abstractions;

public interface IUserAccounts
{
    Task<UserResponse> RegisterAsync(string name, string email, string password);
    Task<UserResponse> LoginAsync(string email, string password);
    Task<UserResponse?> FindAsync(string userId);
    Task LogoutAsync();
}
