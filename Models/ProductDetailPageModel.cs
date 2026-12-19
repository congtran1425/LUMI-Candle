using LUMI_Candle.Services;
using Microsoft.AspNetCore.Routing;

namespace LUMI_Candle.Models;

public sealed record ProductDetailPageModel(
    CustomerProduct Product,
    ProductReviewPage? Reviews,
    ProductReviewFilter Filter,
    ProductReviewInput? Draft = null,
    string? Error = null)
{
    public LUMI_Candle.Services.Catalog.ProductRecommendations Recommendations { get; init; } =
        LUMI_Candle.Services.Catalog.ProductRecommendations.Empty;
}

public sealed record ProductReviewFilter(int? Rating, bool WithImages, string Sort, int Page)
{
    public const string Newest = "moi-nhat";

    public static IReadOnlyList<KeyValuePair<string, string>> SortOptions { get; } = Array.AsReadOnly(
        new KeyValuePair<string, string>[]
        {
            new(Newest, "Mới nhất"),
            new("diem-cao-nhat", "Điểm cao nhất"),
            new("diem-thap-nhat", "Điểm thấp nhất"),
            new("huu-ich-nhat", "Hữu ích nhất")
        });

    public static ProductReviewFilter Default { get; } = new(null, false, Newest, 1);

    public static ProductReviewFilter Read(IQueryCollection query)
    {
        var rating = int.TryParse(query["sao"], out var stars) && stars is >= 1 and <= 5 ? stars : (int?)null;
        var sort = query["sap-xep"].ToString();
        if (!SortOptions.Any(option => option.Key == sort))
            sort = Newest;

        return new(rating, query["anh"] == "1", sort, int.TryParse(query["trang"], out var page) && page > 0 ? page : 1);
    }

    public RouteValueDictionary RouteValues(int productId)
    {
        var route = new RouteValueDictionary { ["id"] = productId };
        if (Rating.HasValue)
            route["sao"] = Rating.Value;
        if (WithImages)
            route["anh"] = 1;
        if (Sort != Newest)
            route["sap-xep"] = Sort;
        if (Page > 1)
            route["trang"] = Page;
        return route;
    }
}

public sealed class ProductReviewInput
{
    public int OrderItemId { get; init; }
    public int Rating { get; init; }
    public string? Comment { get; init; }
    public List<IFormFile> Images { get; init; } = [];
}
