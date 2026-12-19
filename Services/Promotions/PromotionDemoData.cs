using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Promotions;

internal static class PromotionDemoData
{
    internal const string Command = "--seed-demo-promotions";

    internal static async Task<int> SeedAsync(ApplicationDbContext db, AdminPromotionService admin, TimeProvider clock)
    {
        var variants = await db.ProductVariants.AsNoTracking()
            .Where(variant => variant.IsActive && variant.Product.IsActive && variant.Product.Category.IsActive &&
                variant.Price >= 100m && variant.Stock > 0)
            .OrderBy(variant => variant.VariantId)
            .Select(variant => new { variant.VariantId, variant.Price, variant.Stock, variant.Product.ScentGroup.Name })
            .ToListAsync();
        var woody = variants.FirstOrDefault(variant => variant.Name == "Hương gỗ") ?? variants.FirstOrDefault()
            ?? throw new InvalidOperationException("A sellable variant is required to create demo promotions.");
        var seasonal = variants.FirstOrDefault(variant => variant.VariantId != woody.VariantId);
        var now = clock.GetUtcNow();
        var woodyLimit = Math.Min(woody.Stock, 12);
        var examples = new List<PromotionInput>
        {
            Sample("Giảm giá dòng hương gỗ", PromotionKinds.Normal, now.AddDays(-1), null,
                new PromotionItemInput(woody.VariantId, PricingService.PriceAtPercent(woody.Price, 10m), null, null)),
            Sample("Flash Sale 20h", PromotionKinds.Flash, now.AddMinutes(-15), now.AddHours(4),
                new PromotionItemInput(woody.VariantId, PricingService.PriceAtPercent(woody.Price, 25m), woodyLimit, 1)),
            Sample("Flash Sale trưa mai", PromotionKinds.Flash, now.AddDays(1), now.AddDays(1).AddHours(2),
                new PromotionItemInput(woody.VariantId, PricingService.PriceAtPercent(woody.Price, 20m), woodyLimit, 1)),
            Sample("Black Friday", PromotionKinds.Seasonal, now.AddDays(-15), now.AddDays(-12),
                new PromotionItemInput(woody.VariantId, PricingService.PriceAtPercent(woody.Price, 18m), null, null))
        };
        var festive = seasonal ?? woody;
        examples.Add(Sample("Giáng sinh ấm áp", PromotionKinds.Seasonal,
            seasonal is null ? now.AddDays(-7) : now.AddDays(-2),
            seasonal is null ? now.AddDays(-5) : now.AddDays(6),
            new PromotionItemInput(festive.VariantId, PricingService.PriceAtPercent(festive.Price, 15m), null, null)));

        var names = examples.Select(example => example.Name).ToArray();
        var existing = (await db.Promotions.AsNoTracking().Where(promotion => names.Contains(promotion.Name))
            .Select(promotion => promotion.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var example in examples.Where(example => !existing.Contains(example.Name ?? "")))
        {
            await admin.SaveAsync(null, example, CancellationToken.None);
            count++;
        }
        return count;
    }

    private static PromotionInput Sample(string name, string kind, DateTimeOffset startsAt, DateTimeOffset? endsAt,
        PromotionItemInput item) =>
        new(name, kind, PromotionScopes.Selected, null, null, null, startsAt, endsAt, true, null, [item]);
}
