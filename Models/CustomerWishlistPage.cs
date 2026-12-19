using System.Globalization;

namespace LUMI_Candle.Models;

public sealed record WishlistButtonModel(int ProductId, string Sku, string Name, string CssClass = "", bool Saved = false);

public sealed record CustomerCartLine(int Id, int VariantId, string Sku, string Name, string Variant,
    string Price, int Quantity, int Stock, string Image)
{
    public static CustomerCartLine For(CustomerProduct product, CustomerVariant variant, int quantity) =>
        new(product.Id, variant.Id, product.Sku, product.Name, variant.Name,
            variant.Price.ToString("0", CultureInfo.InvariantCulture), quantity, variant.Stock,
            variant.ImagePath ?? product.ImagePath);
}

public sealed record WishlistProduct(int Id, string Sku, string Name, string ImagePath, bool IsAvailable,
    decimal? Price, decimal? OriginalPrice, int? DiscountPercent, CustomerCartLine? CartLine)
{
    public bool InStock => CartLine is not null;
}

public sealed record CustomerWishlistPage(CustomerAccountNavigation Navigation, IReadOnlyList<WishlistProduct> Items);

public sealed record WishlistToggleInput(bool? Saved);
public sealed record WishlistMergeInput(IReadOnlyCollection<string>? Skus);
public sealed record WishlistToggleResult(bool Saved, int Count);
public sealed record WishlistMergeResult(int Added, IReadOnlyList<string> SavedSkus, IReadOnlyList<string> IgnoredSkus);
public sealed record ReorderResult(IReadOnlyList<CustomerCartLine> Added, IReadOnlyList<ReorderSkipped> Skipped);
public sealed record ReorderSkipped(string Name, string Variant, long Quantity, string Reason);
