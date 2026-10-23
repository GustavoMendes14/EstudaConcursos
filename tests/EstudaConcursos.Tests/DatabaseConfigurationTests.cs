using EstudaConcursos.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace EstudaConcursos.Tests;

public sealed class DatabaseConfigurationTests
{
    [Theory]
    [InlineData(null, "localhost")]
    [InlineData("host.docker.internal", "host.docker.internal")]
    public void ContainerOverridesOnlyDatabaseHost(string? host, string expectedHost)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Port=5432;Database=fixture;Username=fixture;Password=synthetic-test-only;SSL Mode=Require;Timeout=7",
            ["Database:Host"] = host
        });
        builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
        using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
        var connection = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        Assert.Equal(expectedHost, connection.Host);
        Assert.Equal(5432, connection.Port);
        Assert.Equal("fixture", connection.Database);
        Assert.Equal("fixture", connection.Username);
        Assert.Equal("synthetic-test-only", connection.Password);
        Assert.Equal(SslMode.Require, connection.SslMode);
        Assert.Equal(7, connection.Timeout);
    }
}
