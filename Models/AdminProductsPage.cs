using System.Globalization;
using LUMI_Candle.Services;

namespace LUMI_Candle.Models;

public sealed record AdminProductsPage(AdminCatalog Catalog, AdminCatalogProduct? Product = null)
{
    public ProductReviewStats? ReviewStats { get; init; }
    public ProductReviewPage? ReviewPage { get; init; }
    public AdminProductReviewFilters? ReviewFilters { get; init; }
    public IReadOnlyDictionary<int, int> UnansweredReviews { get; init; } = new Dictionary<int, int>();

    public IReadOnlyDictionary<int, string> Scents { get; } =
        Catalog.ScentGroups.ToDictionary(group => group.Id, group => group.Name);

    public static string ImageUrl(AdminCatalogProduct product) =>
        "~" + (product.ImagePath ?? "/images/lumi/logo.jpg");

    // The API sends integer VND as strings so JavaScript never rounds large prices.
    public static decimal Price(AdminCatalogVariant variant) =>
        decimal.Parse(variant.Price, CultureInfo.InvariantCulture);
}
