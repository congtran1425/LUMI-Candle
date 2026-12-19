using System.Data;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Promotions;

public sealed record EffectivePrice(int VariantId, decimal OriginalPrice, decimal Price,
    int? DiscountPercent, int? PromotionId, string? PromotionKind, string? PromotionName,
    DateTime? StartsAt, DateTime? EndsAt, int? QuantityLimit, int SoldQuantity, int? PerCustomerLimit,
    decimal FallbackPrice)
{
    public int? RemainingQuantity => QuantityLimit.HasValue ? Math.Max(0, QuantityLimit.Value - SoldQuantity) : null;
}

public sealed record PromotionQuoteRequestLine(int VariantId, int Quantity);

public sealed record PromotionQuoteLine(int VariantId, int Quantity, decimal OriginalPrice,
    decimal UnitPrice, int? PromotionId, string? PromotionName, string? PromotionKind);

public sealed record PromotionCheckoutQuote(IReadOnlyList<PromotionQuoteLine> Lines)
{
    public decimal Subtotal => Lines.Sum(line => line.UnitPrice * line.Quantity);
}

public interface IPricingService
{
    Task<IReadOnlyDictionary<int, EffectivePrice>> GetEffectivePricesAsync(
        IEnumerable<int> variantIds, DateTime nowUtc, CancellationToken cancellationToken);
    Task<PromotionCheckoutQuote> GetCheckoutQuoteAsync(IEnumerable<PromotionQuoteRequestLine> lines,
        string? customerUserId, string? phoneNormalized, DateTime nowUtc, CancellationToken cancellationToken);
}

public sealed class PricingService(ApplicationDbContext db) : IPricingService
{
    internal sealed record Offer(Promotion Promotion, decimal Price, int? QuantityLimit, int? PerCustomerLimit);
    internal sealed record Usage(int? PromotionId, int VariantId, long Sold, long Bought);
    private sealed record VariantOffers(int VariantId, decimal Original, int Stock, Offer? Flash, Offer? Background);

    // The same SQL transaction lock guards discount / quota validation in Admin and
    // the order ledger updates that allocate or release real units.
    internal static async Task LockAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A transaction is required before locking promotions.");

        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            """
            EXEC @result = sys.sp_getapplock @Resource = N'Lumi.ProductPromotions',
                 @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 10000;
            """, [result], cancellationToken);
        if (result.Value is not int code || code < 0)
            throw new CheckoutBusyException();
    }

    public async Task<IReadOnlyDictionary<int, EffectivePrice>> GetEffectivePricesAsync(
        IEnumerable<int> variantIds, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var ids = variantIds.Distinct().ToArray();
        var loaded = await LoadAsync(ids, nowUtc, null, null, cancellationToken);
        return loaded.Offers.ToDictionary(item => item.VariantId, item =>
        {
            var flashUsage = item.Flash is { } flash
                ? loaded.Usage.GetValueOrDefault((flash.Promotion.PromotionId, item.VariantId)) : null;
            var chosen = item.Flash is { } activeFlash && QuantityAvailable(activeFlash, flashUsage) > 0
                ? activeFlash : item.Background;
            var usage = chosen is null ? null : loaded.Usage.GetValueOrDefault((chosen.Promotion.PromotionId, item.VariantId));
            var price = chosen?.Price ?? item.Original;
            return new EffectivePrice(item.VariantId, item.Original, price,
                chosen is null ? null : DiscountPercent(item.Original, price), chosen?.Promotion.PromotionId,
                chosen?.Promotion.Kind, chosen?.Promotion.Name, chosen?.Promotion.StartsAt,
                chosen?.Promotion.EndsAt, chosen?.QuantityLimit, (int)Math.Min(usage?.Sold ?? 0, int.MaxValue),
                chosen?.PerCustomerLimit, item.Background?.Price ?? item.Original);
        });
    }

    public async Task<PromotionCheckoutQuote> GetCheckoutQuoteAsync(IEnumerable<PromotionQuoteRequestLine> lines,
        string? customerUserId, string? phoneNormalized, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var requested = lines.GroupBy(line => line.VariantId).ToDictionary(
            group => group.Key, group => group.Sum(line => line.Quantity));
        if (requested.Any(line => line.Key < 1 || line.Value < 1))
            throw new ArgumentException("Số lượng sản phẩm không hợp lệ.", nameof(lines));

        var loaded = await LoadAsync(requested.Keys, nowUtc, customerUserId, phoneNormalized, cancellationToken);
        if (loaded.Offers.Count != requested.Count)
        {
            var available = loaded.Offers.Select(offer => offer.VariantId).ToHashSet();
            throw new InsufficientStockException(requested.Keys.First(id => !available.Contains(id)));
        }

        var result = new List<PromotionQuoteLine>();
        foreach (var item in loaded.Offers)
        {
            var remaining = requested[item.VariantId];
            if (remaining > item.Stock)
                throw new InsufficientStockException(item.VariantId);

            foreach (var offer in new[] { item.Flash, item.Background }.OfType<Offer>())
            {
                if (remaining == 0)
                    break;
                var usage = loaded.Usage.GetValueOrDefault((offer.Promotion.PromotionId, item.VariantId));
                var allocated = Math.Min(remaining, Math.Min(QuantityAvailable(offer, usage),
                    Remaining(offer.PerCustomerLimit, usage?.Bought)));
                if (allocated == 0)
                    continue;

                result.Add(new PromotionQuoteLine(item.VariantId, allocated, item.Original,
                    offer.Price, offer.Promotion.PromotionId, offer.Promotion.Name, offer.Promotion.Kind));
                remaining -= allocated;
            }
            if (remaining > 0)
                result.Add(new PromotionQuoteLine(item.VariantId, remaining, item.Original, item.Original, null, null, null));
        }
        var subtotal = 0m;
        foreach (var line in result)
        {
            var amount = line.UnitPrice * line.Quantity;
            if (amount > DatabaseMoney.Maximum - subtotal)
                throw new ArgumentException("Tổng tiền vượt giới hạn lưu trữ.", nameof(lines));
            subtotal += amount;
        }
        return new PromotionCheckoutQuote(result);
    }

    internal static int DiscountPercent(decimal original, decimal sale) =>
        (int)decimal.Round((original - sale) * 100 / original, 0, MidpointRounding.AwayFromZero);

    internal static decimal PriceAtPercent(decimal price, decimal percent) =>
        decimal.Floor(price * (100m - percent) / 100m);

    internal static Offer? OfferFor(Promotion promotion, int variantId, decimal original)
    {
        if (promotion.Scope == PromotionScopes.AllProducts && promotion.AllProductsPercent is { } percent)
        {
            var price = PriceAtPercent(original, percent);
            return price > 0 && price < original
                ? new Offer(promotion, price, promotion.AllProductsQuantityLimit, promotion.AllProductsPerCustomerLimit) : null;
        }

        var item = promotion.Items.FirstOrDefault(item => item.VariantId == variantId);
        return item is not null && item.SalePrice > 0 && item.SalePrice < original
            ? new Offer(promotion, item.SalePrice, item.QuantityLimit, item.PerCustomerLimit) : null;
    }

    internal IQueryable<OrderItem> RealPromotionLines() => db.OrderItems.AsNoTracking().Where(line =>
        line.PromotionId.HasValue && line.Order.PaymentMethod == OrderPaymentMethods.Cod &&
        line.Order.Status != OrderStatuses.Cancelled);

    private static int QuantityAvailable(Offer offer, Usage? usage) =>
        Remaining(offer.QuantityLimit, usage?.Sold);

    private static int Remaining(int? limit, long? spent) =>
        limit.HasValue ? (int)Math.Max(0, limit.Value - (spent ?? 0)) : int.MaxValue;

    private async Task<(IReadOnlyList<VariantOffers> Offers, Dictionary<(int, int), Usage> Usage)> LoadAsync(
        IEnumerable<int> variantIds, DateTime nowUtc, string? customerUserId, string? phoneNormalized,
        CancellationToken cancellationToken)
    {
        var ids = variantIds.ToArray();
        if (ids.Length == 0)
            return ([], []);
        var variants = await db.ProductVariants.AsNoTracking()
            .Where(row => ids.Contains(row.VariantId) && row.IsActive && row.Product.IsActive && row.Product.Category.IsActive)
            .OrderBy(row => row.VariantId)
            .Select(row => new { row.VariantId, row.Price, row.Stock }).ToListAsync(cancellationToken);
        var campaigns = await db.Promotions.AsNoTracking()
            .Where(promotion => promotion.IsActive && promotion.StartsAt <= nowUtc &&
                (promotion.EndsAt == null || promotion.EndsAt > nowUtc) &&
                (promotion.Scope == PromotionScopes.AllProducts ||
                    promotion.Items.Any(item => ids.Contains(item.VariantId))))
            .Include(promotion => promotion.Items.Where(item => ids.Contains(item.VariantId)))
            .OrderBy(promotion => promotion.StartsAt).ThenBy(promotion => promotion.PromotionId)
            .ToListAsync(cancellationToken);
        var offers = new List<VariantOffers>(variants.Count);
        foreach (var variant in variants)
        {
            var eligible = campaigns.Select(campaign => OfferFor(campaign, variant.VariantId, variant.Price))
                .OfType<Offer>().ToArray();
            var background = eligible.FirstOrDefault(offer => offer.Promotion.Kind != PromotionKinds.Flash);
            var flash = eligible.FirstOrDefault(offer => offer.Promotion.Kind == PromotionKinds.Flash &&
                (background is null || offer.Price < background.Price));
            offers.Add(new VariantOffers(variant.VariantId, variant.Price, variant.Stock, flash, background));
        }
        if (campaigns.Count == 0)
            return (offers, []);

        var campaignIds = campaigns.Select(campaign => campaign.PromotionId).ToArray();
        var stats = await RealPromotionLines()
            .Where(line => ids.Contains(line.VariantId) && campaignIds.Contains(line.PromotionId!.Value))
            .GroupBy(line => new { line.PromotionId, line.VariantId })
            .Select(group => new Usage(group.Key.PromotionId, group.Key.VariantId,
                group.Sum(line => (long)line.Quantity), group.Sum(line =>
                    (customerUserId != null && line.Order.CustomerUserId == customerUserId) ||
                    (phoneNormalized != null && line.Order.PhoneNormalized == phoneNormalized)
                        ? (long)line.Quantity : 0L)))
            .ToListAsync(cancellationToken);
        return (offers, stats.ToDictionary(stat => (stat.PromotionId!.Value, stat.VariantId)));
    }
}
