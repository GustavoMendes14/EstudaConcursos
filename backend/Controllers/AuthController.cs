using EstudaConcursos.Application;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EstudaConcursos.Controllers;

[Route("api/auth")]
public sealed class AuthController(AccountService accounts, IAntiforgery antiforgery) : AuthenticatedController
{
    [AllowAnonymous]
    [HttpGet("csrf")]
    public IActionResult Csrf()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false,
            SameSite = SameSiteMode.Strict,
            Secure = Request.IsHttps,
            Path = "/"
        });
        return NoContent();
    }
    [AllowAnonymous]
    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<UserResponse>> Register([FromBody] RegisterInput input) =>
        Ok(await accounts.Register(input));

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<UserResponse>> Login([FromBody] LoginInput input) =>
        Ok(await accounts.Login(input));

    [HttpGet("me")]
    public async Task<ActionResult<UserResponse>> Me() => Ok(await accounts.Get(UserId));

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await accounts.Logout();
        return NoContent();
    }
}
