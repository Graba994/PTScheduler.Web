using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

internal static class TrainerSchedule
{
    // Wszystkie zapisy do kalendarza trenera sprawdzają kolizje dopiero po uzyskaniu blokady.
    // Blokada transakcyjna działa także między różnymi procesami aplikacji.
    internal static async Task<IDbContextTransaction?> BeginAsync(ApplicationDbContext db, string trainerId)
    {
        if (!db.Database.IsRelational()) return null;
        var tx = await db.Database.BeginTransactionAsync();
        try
        {
            if (db.Database.IsNpgsql())
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(6017, hashtext({trainerId}))");
            return tx;
        }
        catch
        {
            await tx.DisposeAsync();
            throw;
        }
    }
}
