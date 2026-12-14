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
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = N'Exclusive',
                    @LockOwner = N'Transaction', @LockTimeout = 5000;
                IF @result < 0 THROW 51037, N'Blog write lock unavailable', 1;
                """, token);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
