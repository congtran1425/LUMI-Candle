using System.Globalization;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Routing;

namespace LUMI_Candle.Models;

public sealed record AdminProductReviewFilters(string Query, string Reply, int? Rating, string Sort)
{
    public static AdminProductReviewFilters Create(string? query, string? reply, int? rating, string? sort)
    {
        var trimmed = query?.Trim() ?? string.Empty;
        return new AdminProductReviewFilters(
            trimmed[..Math.Min(trimmed.Length, 120)],
            reply is "chua" or "da" ? reply : string.Empty,
            rating is >= 1 and <= 5 ? rating : null,
            sort is "cu-nhat" or "diem-thap" ? sort : "moi-nhat");
    }

    public RouteValueDictionary ForPage(int productId, int page) => new()
    {
        ["id"] = productId,
        ["tab"] = "danh-gia",
        ["q"] = string.IsNullOrEmpty(Query) ? null : Query,
        ["phan-hoi"] = string.IsNullOrEmpty(Reply) ? null : Reply,
        ["sao"] = Rating,
        ["sap-xep"] = Sort == "moi-nhat" ? null : Sort,
        ["trang"] = page <= 1 ? null : page
    };

    public static string AverageDisplay(decimal average, int count) =>
        count == 0 ? "—" : average.ToString("0.0", CultureInfo.InvariantCulture);
}

public sealed record AdminProductReviewRow(ProductReviewEntry Review, int ProductId, string ReturnUrl,
    bool EditorOpen, string? Draft, string? Error);
