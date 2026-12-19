using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;
using LUMI_Candle.Services.Promotions;

namespace LUMI_Candle.Services;

public interface ICustomerCatalogService
{
    Task<IReadOnlyList<CustomerProduct>> GetActiveProductsAsync(CancellationToken cancellationToken = default);
    Task<CustomerProduct?> GetActiveProductAsync(int productId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CustomerProduct>> GetActiveProductsAsync(IReadOnlyCollection<int> productIds, CancellationToken cancellationToken);
}

public sealed class CustomerCatalogService(ApplicationDbContext db, ProductImageStore images,
    IPricingService pricing, TimeProvider clock) : ICustomerCatalogService
{
    public async Task<IReadOnlyList<CustomerProduct>> GetActiveProductsAsync(CancellationToken cancellationToken = default)
    {
        var products = await ActiveProducts().OrderBy(x => x.ProductId).ToListAsync(cancellationToken);
        return await MapAsync(products, cancellationToken);
    }

    public async Task<CustomerProduct?> GetActiveProductAsync(int productId, CancellationToken cancellationToken = default)
    {
        var product = await ActiveProducts().SingleOrDefaultAsync(x => x.ProductId == productId, cancellationToken);
        return product is null ? null : (await MapAsync([product], cancellationToken))[0];
    }

    public async Task<IReadOnlyList<CustomerProduct>> GetActiveProductsAsync(IReadOnlyCollection<int> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0) return [];
        var products = await ActiveProducts().Where(product => productIds.Contains(product.ProductId)).ToListAsync(cancellationToken);
        return await MapAsync(products, cancellationToken);
    }

    private IQueryable<Product> ActiveProducts() => db.Products.AsNoTracking()
        .Where(x => x.IsActive && x.Category.IsActive && x.Variants.Any(variant => variant.IsActive))
        .Include(x => x.ScentGroup)
        .Include(x => x.Variants.Where(variant => variant.IsActive));

    private async Task<CustomerProduct[]> MapAsync(IReadOnlyList<Product> products, CancellationToken ct)
    {
        var prices = await pricing.GetEffectivePricesAsync(products.SelectMany(product => product.Variants)
            .Select(variant => variant.VariantId), clock.GetUtcNow().UtcDateTime, ct);
        return products.Select(product => Map(product, prices)).ToArray();
    }

    private CustomerProduct Map(Product product, IReadOnlyDictionary<int, EffectivePrice> prices) => new(
        product.ProductId,
        product.SKU,
        product.Name,
        product.ScentGroup.Name,
        product.ScentGroup.Name,
        product.Description ?? string.Empty,
        (product.TopNotes ?? string.Empty, product.HeartNotes ?? string.Empty, product.BaseNotes ?? string.Empty),
        product.Variants.OrderBy(variant => variant.Price).ThenBy(variant => variant.VariantId)
            .Select(variant => new CustomerVariant(
                variant.Name,
                prices.GetValueOrDefault(variant.VariantId)?.Price ?? variant.Price,
                variant.VariantId,
                variant.Stock,
                variant.IsActive,
                images.ResolveVariant(product.SKU, variant) is { } path ? "~" + path : null,
                variant.IsCover) { PromotionPrice = prices.GetValueOrDefault(variant.VariantId) })
            .ToArray())
        {
            CatalogImagePath = "~" + (images.ResolveCover(product) ?? "/images/lumi/logo.jpg")
        };
}
