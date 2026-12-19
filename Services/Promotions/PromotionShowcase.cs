using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Promotions;

public sealed record PromotionDisplayProduct(CustomerProduct Product, CustomerVariant Variant, decimal SalePrice,
    int? QuantityLimit, int Sold);

public sealed record PromotionDisplayCampaign(int Id, string Name, string Kind,
    DateTime StartsAt, DateTime EndsAt, bool Upcoming, IReadOnlyList<PromotionDisplayProduct> Products);

public sealed class PromotionShowcase(ApplicationDbContext db, TimeProvider clock)
{
    public async Task<IReadOnlyList<PromotionDisplayCampaign>> LoadAsync(IReadOnlyList<CustomerProduct> products,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var next = now.AddHours(24);
        var campaigns = await db.Promotions.AsNoTracking().Where(campaign => campaign.IsActive &&
            campaign.EndsAt > now &&
            (campaign.Kind == PromotionKinds.Flash && campaign.StartsAt <= next ||
             campaign.Kind == PromotionKinds.Seasonal && campaign.StartsAt <= now))
            .Include(campaign => campaign.Items).OrderBy(campaign => campaign.StartsAt)
            .ThenBy(campaign => campaign.PromotionId).ToListAsync(ct);
        return campaigns.Select(campaign => Create(campaign, products, now)).Where(group => group.Products.Count > 0).ToArray();
    }

    private static PromotionDisplayCampaign Create(Promotion campaign, IReadOnlyList<CustomerProduct> products, DateTime now)
    {
        var upcoming = campaign.StartsAt > now;
        var cards = products.Select(product => product.Variants
            .Where(variant => variant.Stock > 0)
            .Select(variant => CreateProduct(campaign, product, variant, upcoming))
            .OfType<PromotionDisplayProduct>().MinBy(entry => entry.SalePrice))
            .OfType<PromotionDisplayProduct>().Take(4).ToArray();
        return new PromotionDisplayCampaign(campaign.PromotionId, campaign.Name, campaign.Kind,
            DateTime.SpecifyKind(campaign.StartsAt, DateTimeKind.Utc),
            DateTime.SpecifyKind(campaign.EndsAt!.Value, DateTimeKind.Utc), upcoming, cards);
    }

    private static PromotionDisplayProduct? CreateProduct(Promotion campaign, CustomerProduct product,
        CustomerVariant variant, bool upcoming)
    {
        if (PricingService.OfferFor(campaign, variant.Id, variant.OriginalPrice) is not { } offer)
            return null;
        var effective = variant.PromotionPrice;
        if (campaign.Kind == PromotionKinds.Flash && !upcoming && effective?.PromotionId != campaign.PromotionId)
            return null;
        return new PromotionDisplayProduct(product, variant,
            upcoming ? offer.Price : variant.Price, offer.QuantityLimit,
            effective?.PromotionId == campaign.PromotionId ? effective.SoldQuantity : 0);
    }
}
