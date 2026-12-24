using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LUMI_Candle.Data;

internal static class PostgresDatabase
{
    public static bool IsUniqueViolation(DbUpdateException exception, string? constraint = null) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg &&
        (constraint is null || pg.ConstraintName == constraint);

    public static async Task LockAsync(ApplicationDbContext db, string resource, CancellationToken token,
        bool shared = false, int timeoutMilliseconds = 5000)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("An active transaction is required for a database lock.");

        try
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT set_config('lock_timeout', {timeoutMilliseconds + "ms"}, true)", token);
            if (shared)
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared(hashtextextended({resource}, 0))", token);
            else
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({resource}, 0))", token);
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout TO DEFAULT", token);
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.LockNotAvailable or
            PostgresErrorCodes.DeadlockDetected)
        {
            throw new DatabaseLockUnavailableException(exception);
        }
    }

    [DbFunction("lumi_fold", "public")]
    public static string Fold(string value) => throw new InvalidOperationException("This function is used in database queries.");
}

internal sealed class DatabaseLockUnavailableException(Exception inner) :
    Exception("The database write lock is unavailable.", inner);
