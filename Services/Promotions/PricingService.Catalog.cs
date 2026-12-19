using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Promotions;

// The storefront list, facets and product details must use the same offer and price.
public sealed class CatalogVariantPrice
{
    public int ProductId { get; init; }
    public int VariantId { get; init; }
    public decimal OriginalPrice { get; init; }
    public decimal Price { get; init; }
    public decimal FallbackPrice { get; init; }
    public int? PromotionId { get; init; }
    public string? PromotionKind { get; init; }
    public string? PromotionName { get; init; }
    public DateTime? StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public int? QuantityLimit { get; init; }
    public long SoldQuantity { get; init; }
    public int? PerCustomerLimit { get; init; }
    public int Stock { get; init; }
    public int? WeightGrams { get; init; }
    public string? WickType { get; init; }
}

public sealed partial class PricingService
{
    private sealed class CatalogOffer
    {
        public int VariantId { get; init; }
        public int? PromotionId { get; init; }
        public decimal? Price { get; init; }
        public string? Kind { get; init; }
        public string? Name { get; init; }
        public DateTime? StartsAt { get; init; }
        public DateTime? EndsAt { get; init; }
        public int? QuantityLimit { get; init; }
        public int? PerCustomerLimit { get; init; }
    }

    /// <summary>
    /// Composable SQL projection of the effective price for one unit. Like checkout, an
    /// eligible flash offer takes precedence only when it is cheaper and still has units.
    /// Customer-specific quotas are evaluated by checkout, where the customer is known.
    /// </summary>
    public IQueryable<CatalogVariantPrice> QueryCatalogPrices(DateTime nowUtc)
    {
        var variants = db.ProductVariants.AsNoTracking()
            .Where(variant => variant.IsActive && variant.Product.IsActive && variant.Product.Category.IsActive);
        var campaigns = db.Promotions.AsNoTracking()
            .Where(promotion => promotion.IsActive && promotion.StartsAt <= nowUtc &&
                (promotion.EndsAt == null || promotion.EndsAt > nowUtc));

        var eligibleOffers =
            from variant in variants
            from promotion in campaigns
            join item in db.PromotionItems.AsNoTracking()
                on new { promotion.PromotionId, variant.VariantId } equals new { item.PromotionId, item.VariantId }
                into selectedItems
            from item in selectedItems.DefaultIfEmpty()
            let salePrice = promotion.Scope == PromotionScopes.AllProducts
                ? Math.Floor(variant.Price * (100m - promotion.AllProductsPercent) / 100m ?? 0m)
                : (decimal?)item.SalePrice
            where salePrice > 0 && salePrice < variant.Price
            select new CatalogOffer
            {
                VariantId = variant.VariantId,
                PromotionId = promotion.PromotionId,
                Price = salePrice,
                Kind = promotion.Kind,
                Name = promotion.Name,
                StartsAt = promotion.StartsAt,
                EndsAt = promotion.EndsAt,
                QuantityLimit = promotion.Scope == PromotionScopes.AllProducts ? promotion.AllProductsQuantityLimit : item.QuantityLimit,
                PerCustomerLimit = promotion.Scope == PromotionScopes.AllProducts ? promotion.AllProductsPerCustomerLimit : item.PerCustomerLimit
            };

        var usage = RealPromotionLines()
            .GroupBy(line => new { line.PromotionId, line.VariantId })
            .Select(group => new
            {
                group.Key.PromotionId,
                group.Key.VariantId,
                Sold = (long?)group.Sum(line => (long)line.Quantity)
            });

        return
            from variant in variants
            from background in eligibleOffers
                .Where(offer => offer.VariantId == variant.VariantId && offer.Kind != PromotionKinds.Flash)
                .OrderBy(offer => offer.StartsAt).ThenBy(offer => offer.PromotionId)
                .Take(1).DefaultIfEmpty()
            from flash in eligibleOffers
                .Where(offer => offer.VariantId == variant.VariantId && offer.Kind == PromotionKinds.Flash &&
                    (background.Price == null || offer.Price < background.Price))
                .OrderBy(offer => offer.StartsAt).ThenBy(offer => offer.PromotionId)
                .Take(1).DefaultIfEmpty()
            join flashUsage in usage on new { flash.PromotionId, variant.VariantId }
                equals new { flashUsage.PromotionId, flashUsage.VariantId } into flashTotals
            from flashUsage in flashTotals.DefaultIfEmpty()
            join backgroundUsage in usage on new { background.PromotionId, variant.VariantId }
                equals new { backgroundUsage.PromotionId, backgroundUsage.VariantId } into backgroundTotals
            from backgroundUsage in backgroundTotals.DefaultIfEmpty()
            let useFlash = flash.PromotionId != null &&
                (flash.QuantityLimit == null || (flashUsage.Sold ?? 0) < flash.QuantityLimit)
            select new CatalogVariantPrice
            {
                ProductId = variant.ProductId,
                VariantId = variant.VariantId,
                Stock = variant.Stock,
                WeightGrams = variant.WeightGrams,
                WickType = variant.WickType,
                OriginalPrice = variant.Price,
                Price = (useFlash ? flash.Price : background.Price) ?? variant.Price,
                FallbackPrice = background.Price ?? variant.Price,
                PromotionId = useFlash ? flash.PromotionId : background.PromotionId,
                PromotionKind = useFlash ? flash.Kind : background.Kind,
                PromotionName = useFlash ? flash.Name : background.Name,
                StartsAt = useFlash ? flash.StartsAt : background.StartsAt,
                EndsAt = useFlash ? flash.EndsAt : background.EndsAt,
                QuantityLimit = useFlash ? flash.QuantityLimit : background.QuantityLimit,
                SoldQuantity = (useFlash ? flashUsage.Sold : backgroundUsage.Sold) ?? 0,
                PerCustomerLimit = useFlash ? flash.PerCustomerLimit : background.PerCustomerLimit
            };
    }
}
