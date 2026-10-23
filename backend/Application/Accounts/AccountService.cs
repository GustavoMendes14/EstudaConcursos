using System.ComponentModel.DataAnnotations;
using EstudaConcursos.Application.Abstractions;
namespace EstudaConcursos.Application;

public sealed class AccountService(IUserAccounts accounts)
{
    public Task<UserResponse> Register(RegisterInput input)
    {
        var name = Guard.Text(input.DisplayName, "Nome", 100, 2);
        var email = Guard.Text(input.Email, "E-mail", 254);
        if (!new EmailAddressAttribute().IsValid(email))
            throw new AppException(400, "Informe um e-mail válido.");
        return accounts.RegisterAsync(name, email, input.Password ?? "");
    }
    public Task<UserResponse> Login(LoginInput input) =>
        accounts.LoginAsync(Guard.Text(input.Email, "E-mail", 254), input.Password ?? "");
    public async Task<UserResponse> Get(string userId) =>
        await accounts.FindAsync(userId) ?? throw new AppException(401, "Usuário não encontrado.");
    public Task Logout() => accounts.LogoutAsync();
}
