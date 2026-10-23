using Microsoft.AspNetCore.Identity;
namespace EstudaConcursos.Infrastructure.Identity;

public sealed class User : IdentityUser
{
    public string DisplayName { get; set; } = "";
}
