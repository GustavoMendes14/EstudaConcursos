using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
namespace EstudaConcursos.Infrastructure.Identity;

public sealed class IdentityUserAccounts(UserManager<User> users, SignInManager<User> signIn) : IUserAccounts
{
    private static UserResponse View(User user) => new(user.Id, user.DisplayName, user.Email);
    public async Task<UserResponse> RegisterAsync(string name, string email, string password)
    {
        var user = new User { DisplayName = name, Email = email, UserName = email };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
            throw new AppException(400, result.Errors.Any(e => e.Code.StartsWith("Duplicate", StringComparison.Ordinal))
            ? "Não foi possível cadastrar esse e-mail." : "Use uma senha com pelo menos 8 caracteres, letras maiúsculas, minúsculas e números.");
        await signIn.SignInAsync(user, false);
        return View(user);
    }
    public async Task<UserResponse> LoginAsync(string email, string password)
    {
        var user = await users.FindByNameAsync(email) ?? await users.FindByEmailAsync(email);
        if (user is null)
            throw new AppException(401, "E-mail ou senha inválidos.");
        var result = await signIn.PasswordSignInAsync(user, password, false, lockoutOnFailure: true);
        if (!result.Succeeded)
            throw new AppException(401, result.IsLockedOut
            ? "Muitas tentativas. Aguarde alguns minutos antes de tentar novamente." : "E-mail ou senha inválidos.");
        return View(user);
    }
    public async Task<UserResponse?> FindAsync(string userId)
    {
        var user = await users.FindByIdAsync(userId);
        return user is null ? null : View(user);
    }
    public Task LogoutAsync() => signIn.SignOutAsync();
}
