using System.Globalization;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services.Promotions;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Catalog;

public sealed class ProductQueryService(ApplicationDbContext db, IPricingService pricing,
    BestSellerService bestSellers, ProductImageStore images, TimeProvider clock, IConfiguration configuration)
{
    private sealed class ListingRow
    {
        public int Id { get; init; }
        public string Sku { get; init; } = "";
        public int CategoryId { get; init; }
        public int ScentGroupId { get; init; }
        public DateTime CreatedAt { get; init; }
        public decimal Price { get; init; }
        public decimal Discount { get; init; }
        public decimal? Rating { get; init; }
        public int ReviewCount { get; init; }
        public long Sold { get; init; }
        public DateTime? LastSoldAt { get; init; }
    }

    private sealed record TaxonomyChoice(int Id, string Name, string? ColorHex = null);
    private sealed record TaxonomyOptions(TaxonomyChoice[] Categories, TaxonomyChoice[] Scents);
    private static readonly (string Label, decimal? Min, decimal? Max)[] QuickPrices =
        [("Dưới 200k", null, 199_999m), ("200k – 300k", 200_000m, 300_000m), ("Trên 300k", 300_001m, null)];

    private bool UsesDatabase => configuration.GetValue("Database:UseCustomerCatalog", true);

    public async Task<int> CountAsync(ProductQuery query, CancellationToken ct)
    {
        var database = UsesDatabase;
        query = Normalize(query, await TaxonomiesAsync(database, ct), database);
        var now = clock.GetUtcNow().UtcDateTime;
        var rows = database ? DatabaseRows(query, now) : DemoRows(query);
        return await CountRowsAsync(rows, database, ct);
    }

    public async Task<ProductQueryResult> QueryAsync(ProductQuery query, CancellationToken ct, bool includePrevious = false)
    {
        var database = UsesDatabase;
        var taxonomy = await TaxonomiesAsync(database, ct);
        query = Normalize(query, taxonomy, database);
        var now = clock.GetUtcNow().UtcDateTime;
        IQueryable<ListingRow> Rows(ProductQuery candidate) => database ? DatabaseRows(candidate, now) : DemoRows(candidate);

        var filtered = Rows(query);
        var total = await CountRowsAsync(filtered, database, ct);
        var page = Math.Min(query.Page, Math.Max(1, (total + ProductQuery.PageSize - 1) / ProductQuery.PageSize));
        query = query with { Page = page };
        var sorted = Sort(filtered, query.Sort);
        var window = includePrevious
            ? sorted.Take(page * ProductQuery.PageSize)
            : sorted.Skip((page - 1) * ProductQuery.PageSize).Take(ProductQuery.PageSize);
        var rows = await ReadAsync(window, database, ct);
        var cards = database
            ? await DatabaseCardsAsync(rows, query, now, ct)
            : DemoCards(rows, query);
        var unfilteredTotal = query.FilterCount == 0 ? total : await CountRowsAsync(Rows(query.ClearFilters()), database, ct);
        var facets = await FacetsAsync(query, taxonomy, Rows, database, ct);
        var chips = ActiveFilters(query, facets);
        var suggestion = total <= 3 && query.FilterCount > 0
            ? await SuggestAsync(query, chips, total, Rows, database, ct)
            : null;

        var allPrices = database
            ? pricing.QueryCatalogPrices(now).Where(variant => SearchableProducts(query.Keyword)
                .Select(product => product.ProductId).Contains(variant.ProductId))
            : CustomerCatalog.Products.Where(product => MatchesDemoSearch(product, query.Keyword))
                .SelectMany(DemoPrices).AsQueryable();
        var maxPriceQuery = allPrices.Select(price => (decimal?)price.Price);
        var maximum = database ? await maxPriceQuery.MaxAsync(ct) : maxPriceQuery.DefaultIfEmpty().Max();
        var ceiling = Math.Max(500_000m, decimal.Ceiling((maximum ?? 0m) / 10_000m) * 10_000m);
        ceiling = Math.Min(DatabaseMoney.Maximum, Math.Max(ceiling, Math.Max(query.MinPrice ?? 0, query.MaxPrice ?? 0)));
        return new ProductQueryResult(query, cards, total, unfilteredTotal, facets, 0, ceiling, chips, suggestion, database);
    }

    private static ProductQuery Normalize(ProductQuery query, TaxonomyOptions options, bool database) => query with
    {
        CategoryIds = query.CategoryIds.Where(id => options.Categories.Any(option => option.Id == id)).Distinct().Take(20).ToArray(),
        ScentGroupIds = query.ScentGroupIds.Where(id => options.Scents.Any(option => option.Id == id)).Distinct().Take(20).ToArray(),
        WeightBands = query.WeightBands.Where(ProductQuery.WeightOptions.ContainsKey).Distinct().ToArray(),
        WickTypes = query.WickTypes.Where(ProductQuery.WickOptions.ContainsKey).Distinct().ToArray(),
        OnSaleOnly = database && query.OnSaleOnly,
        Sort = ProductQuery.SortOptions.ContainsKey(query.Sort) && (database || query.Sort != "discount") ? query.Sort : ProductQuery.DefaultSort,
        Page = query.Page is >= 1 and <= ProductQuery.MaxPage ? query.Page : 1
    };

    private async Task<TaxonomyOptions> TaxonomiesAsync(bool database, CancellationToken ct)
    {
        if (!database)
            return new([new(1, "Nến thơm"), new(2, "Bộ quà tặng")],
            [
                new(1, "Thảo mộc & thư giãn", "#b9c4a7"),
                new(2, "Ngọt ngào & ấm áp", "#e2b98f"),
                new(3, "Hương hoa", "#e8b9bd"),
                new(4, "Tươi mát & năng lượng", "#f0d58c"),
                new(5, "Hương gỗ", "#a98b74")
            ]);

        var categories = await db.Categories.AsNoTracking().Where(row => row.IsActive)
            .OrderBy(row => row.SortOrder).ThenBy(row => row.Name)
            .Select(row => new TaxonomyChoice(row.CategoryId, row.Name, null)).ToArrayAsync(ct);
        var scents = await db.ScentGroups.AsNoTracking().Where(row => row.IsActive)
            .OrderBy(row => row.SortOrder).ThenBy(row => row.Name)
            .Select(row => new TaxonomyChoice(row.ScentGroupId, row.Name, row.ColorHex)).ToArrayAsync(ct);
        return new(categories, scents);
    }

    private IQueryable<Product> SearchableProducts(string? keyword)
    {
        var products = db.Products.AsNoTracking().Where(product => product.IsActive && product.Category.IsActive);
        var terms = SearchTerms(keyword);
        foreach (var term in terms)
        {
            var escaped = term.Replace("~", "~~").Replace("%", "~%").Replace("_", "~_").Replace("[", "~[").Replace("]", "~]");
            var pattern = terms.Length == 1 ? "%" + escaped + "%" : "% " + escaped + "%";
            products = products.Where(product => EF.Functions.Like(EF.Functions.Collate(
                (" " + product.Name + " " + product.SKU + " " + product.ScentGroup.Name + " " + (product.Description ?? "") +
                    " " + (product.TopNotes ?? "") + " " + (product.HeartNotes ?? "") + " " + (product.BaseNotes ?? ""))
                    .Replace("đ", "d").Replace("Đ", "D").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Replace("\u00a0", " "),
                "Latin1_General_100_CI_AI"), pattern, "~"));
        }
        return products;
    }

    private static string[] SearchTerms(string? keyword) =>
        VietnameseText.WithoutDiacritics(keyword ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static IQueryable<CatalogVariantPrice> MatchVariants(IQueryable<CatalogVariantPrice> variants, ProductQuery query)
    {
        if (query.InStockOnly) variants = variants.Where(variant => variant.Stock > 0);
        if (query.OnSaleOnly) variants = variants.Where(variant => variant.Price < variant.OriginalPrice);
        if (query.WickTypes.Length > 0)
            variants = variants.Where(variant => variant.WickType != null && query.WickTypes.Contains(variant.WickType));
        if (query.WeightBands.Length > 0)
        {
            var mini = query.WeightBands.Contains("mini");
            var medium = query.WeightBands.Contains("150-200");
            var large = query.WeightBands.Contains("250-300");
            var extra = query.WeightBands.Contains("over-300");
            variants = variants.Where(variant => variant.WeightGrams.HasValue &&
                ((mini && variant.WeightGrams <= 100) ||
                 (medium && variant.WeightGrams >= 101 && variant.WeightGrams <= 220) ||
                 (large && variant.WeightGrams >= 221 && variant.WeightGrams <= 320) ||
                 (extra && variant.WeightGrams > 320)));
        }
        return variants;
    }

    private IQueryable<ListingRow> DatabaseRows(ProductQuery query, DateTime now)
    {
        var products = SearchableProducts(query.Keyword);
        if (query.CategoryIds.Length > 0)
            products = products.Where(product => query.CategoryIds.Contains(product.CategoryId));
        if (query.ScentGroupIds.Length > 0)
            products = products.Where(product => query.ScentGroupIds.Contains(product.ScentGroupId));

        var variants = MatchVariants(pricing.QueryCatalogPrices(now), query);
        var prices = variants.GroupBy(variant => variant.ProductId).Select(group => new
        {
            Id = group.Key,
            Price = group.Min(variant => variant.Price),
            Discount = group.Max(variant => variant.OriginalPrice > 0 && variant.Price < variant.OriginalPrice
                ? (variant.OriginalPrice - variant.Price) * 100m / variant.OriginalPrice : 0m)
        });
        var ratings = db.ProductReviews.AsNoTracking().Where(review => review.DeletedAt == null)
            .GroupBy(review => review.ProductId).Select(group => new
            {
                Id = group.Key,
                Rating = (decimal?)group.Average(review => (decimal)review.Rating),
                Count = (int?)group.Count()
            });
        var sales = bestSellers.Query(90).Select(item => new
        {
            Id = item.ProductId, Sold = (long?)item.SoldQuantity, LastSoldAt = (DateTime?)item.LastOrderAt
        });
        var rows = from product in products
                   join price in prices on product.ProductId equals price.Id
                   join rating in ratings on product.ProductId equals rating.Id into productRatings
                   from rating in productRatings.DefaultIfEmpty()
                   join sale in sales on product.ProductId equals sale.Id into productSales
                   from sale in productSales.DefaultIfEmpty()
                   select new ListingRow
                   {
                       Id = product.ProductId, Sku = product.SKU, CategoryId = product.CategoryId, ScentGroupId = product.ScentGroupId,
                       CreatedAt = product.CreatedAt, Price = price.Price, Discount = price.Discount,
                       Rating = rating.Rating, ReviewCount = rating.Count ?? 0,
                       Sold = sale.Sold ?? 0, LastSoldAt = sale.LastSoldAt
                   };
        return FilterRows(rows, query);
    }

    private static IQueryable<ListingRow> FilterRows(IQueryable<ListingRow> rows, ProductQuery query)
    {
        if (query.MinPrice.HasValue) rows = rows.Where(row => row.Price >= query.MinPrice);
        if (query.MaxPrice.HasValue) rows = rows.Where(row => row.Price <= query.MaxPrice);
        if (query.MinRating.HasValue)
        {
            var threshold = query.MinRating == 5 ? 4.8m : 4m;
            rows = rows.Where(row => row.Rating >= threshold);
        }
        return rows;
    }

    private static IOrderedQueryable<ListingRow> Sort(IQueryable<ListingRow> rows, string sort)
    {
        var ordered = sort switch
        {
            "newest" => rows.OrderByDescending(row => row.CreatedAt),
            "bestseller" => rows.OrderByDescending(row => row.Sold).ThenByDescending(row => row.LastSoldAt),
            "price_asc" => rows.OrderBy(row => row.Price),
            "price_desc" => rows.OrderByDescending(row => row.Price),
            "rating" => rows.OrderByDescending(row => row.Rating).ThenByDescending(row => row.ReviewCount),
            "discount" => rows.OrderByDescending(row => row.Discount),
            _ => rows.OrderBy(FeaturedRank())
        };
        return ordered.ThenBy(row => row.Id);
    }

    private static Expression<Func<ListingRow, int>> FeaturedRank()
    {
        var row = Expression.Parameter(typeof(ListingRow), "row");
        var sku = Expression.Property(row, nameof(ListingRow.Sku));
        var featured = CustomerCatalog.FeaturedSkus;
        Expression rank = Expression.Constant(featured.Length);
        for (var i = featured.Length - 1; i >= 0; i--)
            rank = Expression.Condition(Expression.Equal(sku, Expression.Constant(featured[i])), Expression.Constant(i), rank);
        return Expression.Lambda<Func<ListingRow, int>>(rank, row);
    }

    private async Task<ProductListingCard[]> DatabaseCardsAsync(List<ListingRow> rows, ProductQuery query, DateTime now, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(row => row.Id).ToArray();
        var products = await db.Products.AsNoTracking().Where(product => ids.Contains(product.ProductId))
            .Include(product => product.ScentGroup).Include(product => product.Variants.Where(variant => variant.IsActive))
            .ToDictionaryAsync(product => product.ProductId, ct);
        var variants = (await MatchVariants(pricing.QueryCatalogPrices(now), query)
                .Where(variant => ids.Contains(variant.ProductId)).ToListAsync(ct))
            .ToLookup(variant => variant.ProductId);
        return rows.Where(row => products.ContainsKey(row.Id) && variants.Contains(row.Id))
            .Select(row =>
            {
                var product = products[row.Id];
                return Card(row, product.Name, product.ScentGroup.Name,
                    "~" + (images.ResolveCover(product) ?? "/images/lumi/logo.jpg"), variants[row.Id]);
            }).ToArray();
    }

    private static ProductListingCard Card(ListingRow row, string name, string scent, string image,
        IEnumerable<CatalogVariantPrice> candidates)
    {
        var variants = candidates.ToArray();
        var selected = variants.OrderBy(variant => variant.Price).ThenBy(variant => variant.VariantId).First();
        var weights = variants.Select(variant => variant.WeightGrams).OfType<int>().ToArray();
        var wickNames = ProductQuery.WickOptions.Where(option => variants.Any(variant => variant.WickType == option.Key))
            .Select(option => option.Value).ToArray();
        var weightSummary = weights.Length == 0 ? null : weights.Min() == weights.Max()
            ? $"{weights.Min()}g" : $"{weights.Min()}–{weights.Max()}g";
        var wickSummary = wickNames.Length == 0 ? null : string.Join(", ", wickNames);
        var discount = selected.Price < selected.OriginalPrice
            ? PricingService.DiscountPercent(selected.OriginalPrice, selected.Price) : (int?)null;
        return new(row.Id, row.Sku, name, scent, image, selected.Price, selected.OriginalPrice,
            discount, variants.Any(variant => variant.Stock > 0), row.Rating, row.ReviewCount, wickSummary, weightSummary);
    }

    private async Task<ProductFacets> FacetsAsync(ProductQuery query, TaxonomyOptions taxonomy,
        Func<ProductQuery, IQueryable<ListingRow>> rows, bool database, CancellationToken ct)
    {
        async Task<int> Count(ProductQuery candidate) => await CountRowsAsync(rows(candidate), database, ct);
        var categoryGroups = await ReadAsync(rows(query.WithoutGroup("cat")).GroupBy(row => row.CategoryId)
            .Select(group => new { Id = group.Key, Count = group.Count() }), database, ct);
        var scentGroups = await ReadAsync(rows(query.WithoutGroup("scent")).GroupBy(row => row.ScentGroupId)
            .Select(group => new { Id = group.Key, Count = group.Count() }), database, ct);
        var categoryCounts = categoryGroups.ToDictionary(group => group.Id, group => group.Count);
        var scentCounts = scentGroups.ToDictionary(group => group.Id, group => group.Count);
        var categories = taxonomy.Categories.Select(option => new ProductFacetChoice(option.Id.ToString(CultureInfo.InvariantCulture),
            option.Name, categoryCounts.GetValueOrDefault(option.Id), query.CategoryIds.Contains(option.Id))).ToArray();
        var scents = taxonomy.Scents.Select(option => new ProductFacetChoice(option.Id.ToString(CultureInfo.InvariantCulture),
            option.Name, scentCounts.GetValueOrDefault(option.Id), query.ScentGroupIds.Contains(option.Id), option.ColorHex)).ToArray();

        var prices = new List<ProductPriceChoice>();
        foreach (var range in QuickPrices)
            prices.Add(new(range.Label, range.Min, range.Max,
                await Count(query with { MinPrice = range.Min, MaxPrice = range.Max }),
                query.MinPrice == range.Min && query.MaxPrice == range.Max));

        var weights = new List<ProductFacetChoice>();
        foreach (var option in ProductQuery.WeightOptions)
            weights.Add(new(option.Key, option.Value, await Count(query with { WeightBands = [option.Key] }), query.WeightBands.Contains(option.Key)));
        var wicks = new List<ProductFacetChoice>();
        foreach (var option in ProductQuery.WickOptions)
            wicks.Add(new(option.Key, option.Value, await Count(query with { WickTypes = [option.Key] }), query.WickTypes.Contains(option.Key)));
        var ratings = new ProductFacetChoice[]
        {
            new("5", "5 sao", await Count(query with { MinRating = 5 }), query.MinRating == 5),
            new("4", "từ 4 sao", await Count(query with { MinRating = 4 }), query.MinRating == 4)
        };
        var statuses = new List<ProductFacetChoice>
        {
            new("stock", "Chỉ hiện còn hàng", await Count(query.WithoutGroup("status") with { InStockOnly = true }), query.InStockOnly)
        };
        if (database)
            statuses.Add(new("sale", "Đang giảm giá", await Count(query.WithoutGroup("status") with { OnSaleOnly = true }), query.OnSaleOnly));
        return new(categories, scents, prices, weights, wicks, ratings, statuses);
    }

    private static ActiveProductFilter[] ActiveFilters(ProductQuery query, ProductFacets facets)
    {
        var result = new List<ActiveProductFilter>();
        void Add(string group, string value, string label) =>
            result.Add(new(group, value, label, query.WithoutChoice(group, value).ToQueryString()));

        foreach (var option in facets.Categories.Where(option => option.Selected)) Add("cat", option.Value, option.Label);
        foreach (var option in facets.ScentGroups.Where(option => option.Selected)) Add("scent", option.Value, option.Label);
        if (query.MinPrice.HasValue || query.MaxPrice.HasValue)
        {
            var label = facets.Prices.FirstOrDefault(option => option.Selected)?.Label ??
                (query.MinPrice, query.MaxPrice) switch
                {
                    (decimal min, decimal max) => $"{CustomerCatalog.FormatPrice(min)} – {CustomerCatalog.FormatPrice(max)}",
                    (decimal min, null) => $"Từ {CustomerCatalog.FormatPrice(min)}",
                    (null, decimal max) => $"Đến {CustomerCatalog.FormatPrice(max)}",
                    _ => "Khoảng giá"
                };
            Add("price", "", label);
        }
        foreach (var option in facets.Weights.Where(option => option.Selected)) Add("w", option.Value, option.Label);
        foreach (var option in facets.Wicks.Where(option => option.Selected)) Add("wick", option.Value, option.Label);
        foreach (var option in facets.Ratings.Where(option => option.Selected)) Add("rating", option.Value, option.Label);
        if (query.InStockOnly) Add("stock", "1", "Còn hàng");
        if (query.OnSaleOnly) Add("sale", "1", "Đang giảm giá");
        return result.ToArray();
    }

    private static async Task<ProductFilterSuggestion?> SuggestAsync(ProductQuery query, IReadOnlyList<ActiveProductFilter> chips,
        int total, Func<ProductQuery, IQueryable<ListingRow>> rows, bool database, CancellationToken ct)
    {
        ProductFilterSuggestion? best = null;
        var groups = chips.GroupBy(chip => chip.Group is "stock" or "sale" ? "status" : chip.Group);
        foreach (var group in groups)
        {
            var candidate = query.WithoutGroup(group.Key);
            var additional = await CountRowsAsync(rows(candidate), database, ct) - total;
            if (additional > (best?.AdditionalProducts ?? 0))
                best = new(string.Join(", ", group.Select(chip => chip.Label)), additional, candidate.ToQueryString());
        }
        return best;
    }

    // The existing optional demo storefront uses in-memory seed data; keep the same routes,
    // filter semantics and non-accented search without requiring a database in that mode.
    private static int DemoCategory(CustomerProduct product) => product.Sku.StartsWith("CANDLE-GFT", StringComparison.Ordinal) ? 2 : 1;
    private static int DemoScent(CustomerProduct product) => product.ScentGroup switch
    {
        "Lavender" => 1, "Vanilla" or "Coffee" => 2, "Rose" => 3, "Citrus" => 4, _ => 5
    };

    private static IEnumerable<CatalogVariantPrice> DemoPrices(CustomerProduct product)
    {
        var isCandle = DemoCategory(product) == 1;
        return product.Variants.Where(variant => variant.IsActive).Select(variant =>
        {
            var match = Regex.Match(variant.Name, @"^\s*(\d+)g\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var weight = isCandle && int.TryParse(match.Groups[1].Value, out var grams) && grams is >= 1 and <= 5000 ? grams : (int?)null;
            var name = VietnameseText.WithoutDiacritics(variant.Name);
            return new CatalogVariantPrice
            {
                ProductId = product.Id, VariantId = variant.Id, Price = variant.Price, OriginalPrice = variant.OriginalPrice,
                Stock = variant.Stock, WeightGrams = weight,
                WickType = !isCandle ? null : name.Contains("bac go", StringComparison.Ordinal) ? "wood"
                    : name.Contains("bac cotton", StringComparison.Ordinal) || weight.HasValue ? "cotton" : null
            };
        });
    }

    private static bool MatchesDemoSearch(CustomerProduct product, string? keyword)
    {
        var terms = SearchTerms(keyword);
        if (terms.Length == 0) return true;
        var searchable = VietnameseText.WithoutDiacritics(string.Join(" ", product.Name, product.Sku, product.ScentGroup,
            product.ScentLabel, product.Description, product.Notes.Top, product.Notes.Heart, product.Notes.Base));
        if (terms.Length == 1) return searchable.Contains(terms[0], StringComparison.Ordinal);
        var words = searchable.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return terms.All(term => words.Any(word => word.StartsWith(term, StringComparison.Ordinal)));
    }

    private static IQueryable<ListingRow> DemoRows(ProductQuery query)
    {
        var products = CustomerCatalog.Products.Where(product => MatchesDemoSearch(product, query.Keyword) &&
            (query.CategoryIds.Length == 0 || query.CategoryIds.Contains(DemoCategory(product))) &&
            (query.ScentGroupIds.Length == 0 || query.ScentGroupIds.Contains(DemoScent(product))));
        var rows = from product in products
                   let variants = MatchVariants(DemoPrices(product).AsQueryable(), query).ToArray()
                   where variants.Length > 0
                   select new ListingRow
                   {
                       Id = product.Id, Sku = product.Sku, CategoryId = DemoCategory(product),
                       ScentGroupId = DemoScent(product), Price = variants.Min(variant => variant.Price)
                   };
        return FilterRows(rows.AsQueryable(), query);
    }

    private static ProductListingCard[] DemoCards(List<ListingRow> rows, ProductQuery query) =>
        rows.Select(row =>
        {
            var product = CustomerCatalog.Products.Single(item => item.Id == row.Id);
            return Card(row, product.Name, product.ScentText, product.ImagePath, MatchVariants(DemoPrices(product).AsQueryable(), query));
        }).ToArray();

    private static Task<int> CountRowsAsync(IQueryable<ListingRow> rows, bool database, CancellationToken ct) =>
        database ? rows.CountAsync(ct) : Task.FromResult(rows.Count());

    private static Task<List<T>> ReadAsync<T>(IQueryable<T> rows, bool database, CancellationToken ct) =>
        database ? rows.ToListAsync(ct) : Task.FromResult(rows.ToList());
}
