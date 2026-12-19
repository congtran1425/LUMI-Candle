using System.Data;
using System.Security.Cryptography;
using System.Text;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LUMI_Candle.Services.Customers;

public sealed class WishlistException(string message) : InvalidOperationException(message);

public sealed class WishlistService(ApplicationDbContext db, ICustomerCatalogService catalog,
    ProductImageStore images, TimeProvider clock)
{
    public const int MaxItems = 100;

    public async Task<IReadOnlyList<int>> GetProductIdsAsync(string userId, CancellationToken ct) =>
        await ItemsFor(userId).AsNoTracking().Select(item => item.ProductId).ToArrayAsync(ct);

    public Task<int> CountSavesAsync(int productId, CancellationToken ct) =>
        db.WishlistItems.CountAsync(item => item.ProductId == productId, ct);

    // An explicit desired state makes repeated requests from tabs and retried
    // requests idempotent. A request without a desired state toggles once.
    public async Task<WishlistToggleResult> ToggleAsync(string userId, int productId, CancellationToken ct,
        bool? saved = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AcquireCustomerLockAsync(transaction, userId, ct);

        var existing = await ItemsFor(userId).SingleOrDefaultAsync(item => item.ProductId == productId, ct);
        var desired = saved ?? (existing is null);
        if (desired && existing is null)
        {
            if (!await AvailableProducts().AnyAsync(product => product.ProductId == productId, ct))
                throw new WishlistException("Sản phẩm hiện không còn bán.");
            if (await ItemsFor(userId).CountAsync(ct) >= MaxItems)
                throw new WishlistException($"Danh sách yêu thích đã đủ {MaxItems} sản phẩm.");

            db.WishlistItems.Add(new WishlistItem
            {
                CustomerUserId = userId, ProductId = productId, CreatedAt = clock.GetUtcNow().UtcDateTime
            });
        }
        else if (!desired && existing is not null)
        {
            db.WishlistItems.Remove(existing);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new WishlistToggleResult(desired, await CountSavesAsync(productId, ct));
    }

    public async Task<WishlistMergeResult> MergeAsync(string userId, IReadOnlyCollection<string> skus, CancellationToken ct)
    {
        if (skus.Count > MaxItems || skus.Any(sku => string.IsNullOrWhiteSpace(sku) || sku.Length > 50))
            throw new ArgumentException("Mỗi lần chỉ có thể đồng bộ tối đa 100 mã sản phẩm, mỗi mã tối đa 50 ký tự.");

        var codes = skus.Select(sku => sku.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (codes.Length == 0) return new WishlistMergeResult(0, [], []);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AcquireCustomerLockAsync(transaction, userId, ct);

        var existing = (await GetProductIdsAsync(userId, ct)).ToHashSet();
        var products = await db.Products.AsNoTracking().Where(product => codes.Contains(product.SKU))
            .Select(product => new
            {
                product.ProductId, product.SKU,
                Available = product.IsActive && product.Category.IsActive && product.Variants.Any(variant => variant.IsActive)
            }).ToListAsync(ct);
        var bySku = products.ToDictionary(product => product.SKU, StringComparer.OrdinalIgnoreCase);
        var now = clock.GetUtcNow().UtcDateTime;
        var reconciled = new List<string>();
        var ignored = new List<string>();
        var added = 0;

        foreach (var code in codes)
        {
            var product = bySku.GetValueOrDefault(code);
            if (product is not null && existing.Contains(product.ProductId))
            {
                reconciled.Add(code);
                continue;
            }

            if (product is null || !product.Available)
            {
                ignored.Add(code);
                continue;
            }

            // Leave unsaved valid codes with the browser so a later visit can
            // finish the merge after the customer makes room.
            if (existing.Count >= MaxItems) continue;

            db.WishlistItems.Add(new WishlistItem
            {
                CustomerUserId = userId, ProductId = product.ProductId, CreatedAt = now
            });
            existing.Add(product.ProductId);
            reconciled.Add(code);
            added++;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new WishlistMergeResult(added, reconciled, ignored);
    }

    public async Task<IReadOnlyList<WishlistProduct>> GetPageAsync(string userId, CancellationToken ct)
    {
        var saved = await ItemsFor(userId).AsNoTracking()
            .Include(item => item.Product).ThenInclude(product => product.Variants)
            .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.WishlistItemId)
            .ToListAsync(ct);
        if (saved.Count == 0) return [];

        var active = (await catalog.GetActiveProductsAsync(saved.Select(item => item.ProductId).ToArray(), ct))
            .ToDictionary(product => product.Id);

        return saved.Select(item =>
        {
            var product = item.Product;
            if (active.TryGetValue(item.ProductId, out var available))
            {
                var purchasable = CheapestInStock(available);
                var display = purchasable ?? available.StartingVariant;
                return new WishlistProduct(available.Id, available.Sku, available.Name, available.ImagePath, true,
                    display.Price, display.OriginalPrice, display.PromotionPrice?.DiscountPercent,
                    purchasable is null ? null : CustomerCartLine.For(available, purchasable, 1));
            }

            // A saved product remains visible even after the product, its
            // category, or all of its variants are taken off sale.
            var basePrice = product.Variants.MinBy(variant => variant.Price)?.Price;
            return new WishlistProduct(product.ProductId, product.SKU, product.Name,
                "~" + (images.ResolveCover(product) ?? "/images/lumi/logo.jpg"), false,
                basePrice, basePrice, null, null);
        }).ToArray();
    }

    public async Task<CustomerCartLine?> GetCartLineAsync(string userId, int productId, CancellationToken ct)
    {
        if (!await ItemsFor(userId).AnyAsync(item => item.ProductId == productId, ct)) return null;
        var product = await catalog.GetActiveProductAsync(productId, ct);
        if (product is null || CheapestInStock(product) is not { } variant)
            throw new WishlistException("Sản phẩm hiện đã hết hàng hoặc ngừng bán.");
        return CustomerCartLine.For(product, variant, 1);
    }

    private static CustomerVariant? CheapestInStock(CustomerProduct product) =>
        product.Variants.Where(variant => variant.IsActive && variant.Stock > 0)
            .OrderBy(variant => variant.Price).ThenBy(variant => variant.Id).FirstOrDefault();

    private IQueryable<WishlistItem> ItemsFor(string userId) =>
        db.WishlistItems.Where(item => item.CustomerUserId == userId);

    private IQueryable<Product> AvailableProducts() =>
        db.Products.Where(product => product.IsActive && product.Category.IsActive &&
            product.Variants.Any(variant => variant.IsActive));

    // Serialize add, remove and merge for one customer across all app
    // instances so the count limit and unique key also hold under concurrency.
    private async Task AcquireCustomerLockAsync(IDbContextTransaction transaction, string userId, CancellationToken ct)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 5000;
            SELECT @result;
            """;
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255)
        {
            Value = "LUMI:Wishlist:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId)))
        });
        var result = await command.ExecuteScalarAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (result is not int code || code < 0)
            throw new WishlistException("Danh sách yêu thích đang được cập nhật. Vui lòng thử lại.");
    }
}
