using LUMI_Candle.Data;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record ProductImageEntry(string Path, string Name, Guid? UploadId, bool InUse);

public sealed class ProductImageLibrary(ApplicationDbContext db, ProductImageStore images, ILogger<ProductImageLibrary> logger)
{
    public string? Resolve(string? path) => images.Resolve(path);

    public Task<string> SaveAsync(IFormFile image, CancellationToken cancellationToken) =>
        images.SaveAsync(image, cancellationToken);

    private IQueryable<string?> References() =>
        db.Products.Select(p => p.ImagePath).Concat(db.ProductVariants.Select(v => v.ImagePath));

    public async Task<ProductImageEntry[]> ListAsync(CancellationToken cancellationToken)
    {
        var paths = await References().Where(path => path != null).Distinct().ToListAsync(cancellationToken);
        var used = paths.Select(images.Resolve).ToHashSet(StringComparer.Ordinal);
        return images.ListImages().Select(item =>
            new ProductImageEntry(item.Path, item.Name, item.UploadId, used.Contains(item.Path))).ToArray();
    }

    public async Task<bool> DeleteAsync(Guid key, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(true, cancellationToken);
        var path = ProductImageStore.UploadUrl(key);
        if (await References().AnyAsync(reference => reference == path, cancellationToken))
            return false;
        images.Delete(key);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    // A legacy upload can have been picked by another editor before a failed write is rolled back.
    internal async Task DiscardUnusedAsync(string path)
    {
        if (!ProductImageStore.TryUpload(path, out var key)) return;
        try
        {
            await DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not clean up product upload {Key} after a failed write.", key);
        }
    }

    // Product saves can run together. Deletion must wait until every pending reference is committed.
    internal Task LockForSaveAsync(CancellationToken cancellationToken) => LockAsync(false, cancellationToken);

    private Task LockAsync(bool exclusive, CancellationToken cancellationToken)
    {
        var mode = exclusive ? "Exclusive" : "Shared";
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'LumiProductImages', @LockMode = {mode},
                @LockOwner = 'Transaction', @LockTimeout = 5000;
            IF @result < 0 THROW 51011, 'Product image library is busy.', 1;
            """, cancellationToken);
    }
}
