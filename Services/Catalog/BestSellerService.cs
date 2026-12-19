using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LUMI_Candle.Services.Catalog;

public sealed class BestSellerItem
{
    public int ProductId { get; init; }
    public long SoldQuantity { get; init; }
    public DateTime LastOrderAt { get; init; }
}

public sealed class BestSellerService(ApplicationDbContext db, TimeProvider clock, IMemoryCache cache)
{
    public IQueryable<OrderItem> CompletedLines(int days)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var since = now.AddDays(-days);
        return db.OrderItems.AsNoTracking().Where(line =>
            line.Order.PaymentMethod == OrderPaymentMethods.Cod &&
            line.Order.Status == OrderStatuses.Completed &&
            line.Order.OrderDate >= since && line.Order.OrderDate <= now);
    }

    // Keep the ranking composable in SQL for catalog sorting and reuse the same
    // definition of sales for the homepage and recommendation service.
    public IQueryable<BestSellerItem> Query(int days) =>
        CompletedLines(days).GroupBy(line => line.Variant.ProductId)
            .Select(group => new BestSellerItem
            {
                ProductId = group.Key,
                SoldQuantity = group.Sum(line => (long)line.Quantity),
                LastOrderAt = group.Max(line => line.Order.OrderDate)
            });

    public async Task<IReadOnlyList<BestSellerItem>> GetRankingAsync(int days, CancellationToken ct)
    {
        // Cache the sales totals only. Stock, visibility and price are read afresh.
        return (await cache.GetOrCreateAsync(("catalog-bestseller", days), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(days == 30 ? 60 : 10);
            return await Query(days).OrderByDescending(row => row.SoldQuantity)
                .ThenByDescending(row => row.LastOrderAt)
                .ThenBy(row => row.ProductId).ToListAsync(ct);
        }))!;
    }

    public async Task<IReadOnlyList<BestSellerItem>> GetTopAsync(int days, int take, CancellationToken ct)
    {
        if (take <= 0) return [];
        var ranking = await GetRankingAsync(days, ct);
        var available = await db.Products.AsNoTracking()
            .Where(product => product.IsActive && product.Category.IsActive &&
                product.Variants.Any(variant => variant.IsActive && variant.Stock > 0))
            .Select(product => product.ProductId).ToHashSetAsync(ct);
        return ranking.Where(item => available.Contains(item.ProductId)).Take(take).ToArray();
    }
}
