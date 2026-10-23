using EstudaConcursos.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace EstudaConcursos.Tests;

internal sealed class ApiTestApplication : WebApplicationFactory<Program>
{
    public SqliteConnection Connection { get; } = new("Data Source=:memory:");
    public ApiTestApplication() => Connection.Open();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<StudyDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<StudyDbContext>>();
            services.AddDbContext<StudyDbContext>(options => options.UseSqlite(Connection));
        });
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            Connection.Dispose();
    }
}
