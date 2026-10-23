using System.Data.Common;
using EstudaConcursos.Application;
using EstudaConcursos.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
namespace EstudaConcursos.Infrastructure;

public sealed class DatabaseHealth(StudyDbContext db) : IDatabaseHealth
{
    public async Task<HealthResponse> CheckAsync(CancellationToken ct)
    {
        try
        {
            var pending = await db.Database.GetPendingMigrationsAsync(ct);
            if (pending.Any())
                return new("migrations_pending");
            return new(await db.Database.CanConnectAsync(ct) ? "ok" : "database_unavailable");
        }
        catch (DbException) { return new("database_unavailable"); }
    }
}
