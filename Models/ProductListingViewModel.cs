using System.Globalization;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Http;

namespace LUMI_Candle.Models;

public sealed record ProductQuery(string? Keyword, int[] CategoryIds, int[] ScentGroupIds,
    decimal? MinPrice, decimal? MaxPrice, string[] WeightBands, string[] WickTypes,
    int? MinRating, bool InStockOnly, bool OnSaleOnly, string Sort, int Page)
{
    public const int PageSize = 12;
    public const int MaxPage = 50;
    public const string DefaultSort = "featured";

    public static readonly IReadOnlyDictionary<string, string> SortOptions = new Dictionary<string, string>
    {
        [DefaultSort] = "Nổi bật",
        ["newest"] = "Mới nhất",
        ["bestseller"] = "Bán chạy",
        ["price_asc"] = "Giá: thấp đến cao",
        ["price_desc"] = "Giá: cao đến thấp",
        ["rating"] = "Đánh giá cao",
        ["discount"] = "Giảm nhiều nhất"
    };

    public static readonly IReadOnlyDictionary<string, string> WeightOptions = new Dictionary<string, string>
    {
        ["mini"] = "Mini ≤ 100g",
        ["150-200"] = "150 – 200g",
        ["250-300"] = "250 – 300g",
        ["over-300"] = "Trên 300g"
    };

    public static readonly IReadOnlyDictionary<string, string> WickOptions = new Dictionary<string, string>
    {
        ["wood"] = "Bấc gỗ",
        ["cotton"] = "Bấc cotton"
    };

    public string SortLabel => SortOptions[Sort];
    public int FilterCount => CategoryIds.Length + ScentGroupIds.Length + WeightBands.Length + WickTypes.Length +
        (MinPrice.HasValue || MaxPrice.HasValue ? 1 : 0) + (MinRating.HasValue ? 1 : 0) +
        (InStockOnly ? 1 : 0) + (OnSaleOnly ? 1 : 0);

    public static ProductQuery Read(IQueryCollection values, bool search = false)
    {
        var keyword = search ? values["q"].ToString().Trim() : null;
        if (keyword?.Length > 100) keyword = keyword[..100];
        if (string.IsNullOrWhiteSpace(keyword)) keyword = null;

        var min = ParsePrice(values["min"].ToString());
        var max = ParsePrice(values["max"].ToString());
        if (min > max) (min, max) = (max, min);
        var sort = values["sort"].ToString();
        var page = int.TryParse(values["page"], out var parsedPage) && parsedPage is >= 1 and <= MaxPage ? parsedPage : 1;
        var rating = int.TryParse(values["rating"], out var parsedRating) && parsedRating is 4 or 5 ? parsedRating : (int?)null;
        return new ProductQuery(keyword, ParseIds(values, "cat"), ParseIds(values, "scent"), min, max,
            Tokens(values, "w").Where(WeightOptions.ContainsKey).Distinct().ToArray(),
            Tokens(values, "wick").Where(WickOptions.ContainsKey).Distinct().ToArray(),
            rating, values["stock"] == "1", values["sale"] == "1", SortOptions.ContainsKey(sort) ? sort : DefaultSort, page);
    }

    private static IEnumerable<string> Tokens(IQueryCollection query, string key) =>
        query[key].SelectMany(value => (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Take(20);

    private static int[] ParseIds(IQueryCollection values, string name) =>
        Tokens(values, name).Select(value => int.TryParse(value, out var id) ? id : 0)
            .Where(id => id > 0).Distinct().ToArray();

    private static decimal? ParsePrice(string value)
    {
        var normalized = value.Trim().TrimEnd('đ', '₫').Trim();
        // The form accepts Vietnamese thousands separators. URLs are canonical whole VND.
        if (normalized.Contains('.') &&
            !System.Text.RegularExpressions.Regex.IsMatch(normalized, @"^\d{1,3}(\.\d{3})+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            return null;
        normalized = normalized.Replace(".", string.Empty);
        return decimal.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            && DatabaseMoney.IsWholeVnd(amount) ? amount : null;
    }

    public ProductQuery ClearFilters() => this with
    {
        CategoryIds = [], ScentGroupIds = [], MinPrice = null, MaxPrice = null,
        WeightBands = [], WickTypes = [], MinRating = null, InStockOnly = false, OnSaleOnly = false, Page = 1
    };

    public ProductQuery WithoutGroup(string group) => group switch
    {
        "cat" => this with { CategoryIds = [], Page = 1 },
        "scent" => this with { ScentGroupIds = [], Page = 1 },
        "price" => this with { MinPrice = null, MaxPrice = null, Page = 1 },
        "w" => this with { WeightBands = [], Page = 1 },
        "wick" => this with { WickTypes = [], Page = 1 },
        "rating" => this with { MinRating = null, Page = 1 },
        "status" => this with { InStockOnly = false, OnSaleOnly = false, Page = 1 },
        _ => this
    };

    public ProductQuery WithoutChoice(string group, string value) => group switch
    {
        "cat" when int.TryParse(value, out var id) => this with { CategoryIds = CategoryIds.Where(item => item != id).ToArray(), Page = 1 },
        "scent" when int.TryParse(value, out var id) => this with { ScentGroupIds = ScentGroupIds.Where(item => item != id).ToArray(), Page = 1 },
        "w" => this with { WeightBands = WeightBands.Where(item => item != value).ToArray(), Page = 1 },
        "wick" => this with { WickTypes = WickTypes.Where(item => item != value).ToArray(), Page = 1 },
        "stock" => this with { InStockOnly = false, Page = 1 },
        "sale" => this with { OnSaleOnly = false, Page = 1 },
        _ => WithoutGroup(group)
    };

    public string ToQueryString()
    {
        var values = new List<KeyValuePair<string, string?>>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) values.Add(new(key, value));
        }
        Add("q", Keyword);
        Add("cat", string.Join(',', CategoryIds));
        Add("scent", string.Join(',', ScentGroupIds));
        Add("min", MinPrice?.ToString("0", CultureInfo.InvariantCulture));
        Add("max", MaxPrice?.ToString("0", CultureInfo.InvariantCulture));
        Add("w", string.Join(',', WeightBands));
        Add("wick", string.Join(',', WickTypes));
        Add("rating", MinRating?.ToString(CultureInfo.InvariantCulture));
        Add("stock", InStockOnly ? "1" : null);
        Add("sale", OnSaleOnly ? "1" : null);
        Add("sort", Sort != DefaultSort ? Sort : null);
        Add("page", Page > 1 ? Page.ToString(CultureInfo.InvariantCulture) : null);
        return QueryString.Create(values).Value ?? string.Empty;
    }
}

public sealed record ProductListingCard(int Id, string Sku, string Name, string Scent, string ImagePath,
    decimal Price, decimal OriginalPrice, int? DiscountPercent, bool InStock,
    decimal? Rating, int ReviewCount, string? WickSummary, string? WeightSummary)
{
    public string PriceText => CustomerCatalog.FormatPrice(Price);
    public string OriginalPriceText => CustomerCatalog.FormatPrice(OriginalPrice);
    public string? RatingText => Rating?.ToString("0.0", CultureInfo.InvariantCulture);
    public string AttributeText => string.Join(" · ", new[] { WickSummary, WeightSummary }.Where(value => !string.IsNullOrEmpty(value)));
}

public sealed record ProductFacetChoice(string Value, string Label, int Count, bool Selected, string? ColorHex = null);
public sealed record ProductPriceChoice(string Label, decimal? Min, decimal? Max, int Count, bool Selected);

public sealed record ProductFacets(
    IReadOnlyList<ProductFacetChoice> Categories,
    IReadOnlyList<ProductFacetChoice> ScentGroups,
    IReadOnlyList<ProductPriceChoice> Prices,
    IReadOnlyList<ProductFacetChoice> Weights,
    IReadOnlyList<ProductFacetChoice> Wicks,
    IReadOnlyList<ProductFacetChoice> Ratings,
    IReadOnlyList<ProductFacetChoice> Statuses);

public sealed record ActiveProductFilter(string Group, string Value, string Label, string RemoveQuery);
public sealed record ProductFilterSuggestion(string Label, int AdditionalProducts, string RemoveQuery);

public sealed record ProductQueryResult(ProductQuery Query, IReadOnlyList<ProductListingCard> Items,
    int Total, int TotalWithoutFilters, ProductFacets Facets, decimal PriceFloor, decimal PriceCeiling,
    IReadOnlyList<ActiveProductFilter> ActiveFilters, ProductFilterSuggestion? Suggestion, bool SupportsDiscounts)
{
    public int ShownCount => Math.Min(Total, Query.Page * ProductQuery.PageSize);
    public bool HasMore => ShownCount < Total && Query.Page < ProductQuery.MaxPage;
    public string QueryString => Query.ToQueryString();
    public string ClearQuery => Query.ClearFilters().ToQueryString();
    public string NextQuery => (Query with { Page = Math.Min(ProductQuery.MaxPage, Query.Page + 1) }).ToQueryString();
}

public sealed record ProductListingViewModel(ProductQuery Query, ProductQueryResult? Result, bool IsSearch)
{
    public bool HasSearched => !IsSearch || !string.IsNullOrWhiteSpace(Query.Keyword);
}
