using EstudaConcursos.Configuration;
using EstudaConcursos.Infrastructure;
using EstudaConcursos.Middleware;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16 * 1024 * 1024);
builder.Services.AddApiServices().AddApplicationServices().AddInfrastructure(builder.Configuration, builder.Environment);

var app = builder.Build();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseMiddleware<ApiSecurityMiddleware>();

if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.MapControllers();

if (args.Contains("--migrate"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<StudyDbContext>().Database.MigrateAsync();
    return;
}
app.Run();

public partial class Program
{
}
