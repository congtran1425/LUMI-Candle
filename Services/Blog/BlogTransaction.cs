using LUMI_Candle.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LUMI_Candle.Services.Blog;

internal static class BlogTransaction
{
    public static async Task<IDbContextTransaction> BeginAsync(ApplicationDbContext db, string resource, CancellationToken token)
    {
        var transaction = await db.Database.BeginTransactionAsync(token);
        try
        {
            await PostgresDatabase.LockAsync(db, resource, token);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
