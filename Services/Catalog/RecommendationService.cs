using LUMI_Candle.Data;
using LUMI_Candle.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LUMI_Candle.Services.Catalog;

public sealed record RecommendedProduct(CustomerProduct Product, string ReasonCode, string ReasonText,
    decimal? Rating = null, int? PreferredVariantId = null)
{
    public IEnumerable<CustomerVariant> AvailableVariants => Product.Variants
        .Where(variant => variant.IsActive && variant.Stock > 0)
        .OrderBy(variant => variant.Price).ThenBy(variant => variant.Id);

    public CustomerVariant StartingVariant => AvailableVariants.First();
    public CustomerVariant DefaultVariant => AvailableVariants
        .FirstOrDefault(variant => variant.Id == PreferredVariantId) ?? StartingVariant;
}

public sealed record BoughtTogetherResult(CustomerProduct? Current, IReadOnlyList<RecommendedProduct> Products,
    bool BasedOnOrders)
{
    public static BoughtTogetherResult Empty { get; } = new(null, [], false);
}

public sealed record ProductRecommendations(BoughtTogetherResult BoughtTogether, IReadOnlyList<RecommendedProduct> Related)
{
    public static ProductRecommendations Empty { get; } = new(BoughtTogetherResult.Empty, []);
}

public sealed class RecommendationService(ApplicationDbContext db, ICustomerCatalogService catalog,
    BestSellerService bestSellers, IMemoryCache cache)
{
    // The initial catalog migration gives the Gift Set category a stable ID.
    // Using the ID keeps recommendations working when an Admin renames the category.
    private const int GiftCategoryId = 2;
    private sealed record Candidate(CustomerProduct Product, int CategoryId, int ScentGroupId,
        DateTime CreatedAt, decimal? Rating)
    {
        public bool Gift => CategoryId == GiftCategoryId;
        public bool Available => Product.Variants.Any(variant => variant.IsActive && variant.Stock > 0);
        public decimal Price => Product.Variants.Where(variant => variant.IsActive && variant.Stock > 0)
            .Select(variant => variant.Price).DefaultIfEmpty(Product.BasePrice).Min();
    }

    private sealed record CatalogSnapshot(IReadOnlyDictionary<int, Candidate> Products,
        IReadOnlyDictionary<int, BestSellerItem> Sales)
    {
        public IEnumerable<Candidate> RankedAvailable => Products.Values.Where(product => product.Available)
            .OrderByDescending(product => Sales.GetValueOrDefault(product.Product.Id)?.SoldQuantity ?? 0)
            .ThenByDescending(product => Sales.GetValueOrDefault(product.Product.Id)?.LastOrderAt ?? DateTime.MinValue)
            .ThenByDescending(product => product.CreatedAt).ThenBy(product => product.Product.Id);

        public RecommendedProduct Recommend(Candidate product, string reason, string text, int? variantId = null) =>
            new(product.Product, reason, text, product.Rating, variantId);

        public RecommendedProduct Fallback(Candidate product) =>
            Sales.ContainsKey(product.Product.Id)
                ? Recommend(product, "bestseller", "Bán chạy")
                : Recommend(product, "suggested", "Gợi ý từ LUMI");
    }

    private sealed record ProductPair(int SourceId, int ProductId, int Orders);
    private sealed record VariantPair(int SourceId, int ProductId, int VariantId, int Orders);
    private sealed record CoPurchases(IReadOnlyList<ProductPair> Products, IReadOnlyList<VariantPair> Variants);
    private sealed record RelatedChoice(int ProductId, string ReasonCode);

    public async Task<ProductRecommendations> GetProductRecommendationsAsync(int productId, CancellationToken ct)
    {
        var snapshot = await LoadCatalogAsync(ct);
        if (!snapshot.Products.TryGetValue(productId, out var current))
            return ProductRecommendations.Empty;

        var bought = await BoughtTogetherAsync(snapshot, current, ct);
        var related = Related(snapshot, current, bought.Products.Select(product => product.Product.Id).ToHashSet(), 8);
        return new ProductRecommendations(bought, related);
    }

    public async Task<BoughtTogetherResult> GetBoughtTogetherAsync(int productId, CancellationToken ct) =>
        (await GetProductRecommendationsAsync(productId, ct)).BoughtTogether;

    public async Task<IReadOnlyList<RecommendedProduct>> GetRelatedAsync(int productId, int take, CancellationToken ct) =>
        (await GetProductRecommendationsAsync(productId, ct)).Related.Take(Math.Clamp(take, 0, 8)).ToArray();

    public async Task<IReadOnlyList<RecommendedProduct>> GetCartSuggestionsAsync(
        IReadOnlyCollection<int> variantIds, int take, CancellationToken ct)
    {
        take = Math.Clamp(take, 0, 4);
        if (take == 0) return [];

        var snapshot = await LoadCatalogAsync(ct);
        var ids = variantIds.Where(id => id > 0).Distinct().Take(50).ToArray();
        var matches = await db.ProductVariants.AsNoTracking().Where(variant => ids.Contains(variant.VariantId))
            .Select(variant => new { variant.VariantId, variant.ProductId })
            .ToDictionaryAsync(variant => variant.VariantId, variant => variant.ProductId, ct);
        // Also exclude a hidden or no-longer-stocked product that is already in the cart.
        var cartIds = ids.Where(matches.ContainsKey).Select(id => matches[id]).Distinct().ToArray();
        var cart = cartIds.Where(snapshot.Products.ContainsKey).Select(id => snapshot.Products[id]).ToArray();
        var available = snapshot.RankedAvailable.Where(candidate => !cartIds.Contains(candidate.Product.Id)).ToArray();
        if (cart.Length == 0)
            return available.Take(take).Select(snapshot.Fallback).ToArray();

        var purchases = await ReadCoPurchasesAsync(cart.Select(candidate => candidate.Product.Id).ToArray(), ct);
        var byCandidate = purchases.Products.Where(pair => pair.Orders >= 2)
            .GroupBy(pair => pair.ProductId)
            .Select(group => new
            {
                ProductId = group.Key,
                Orders = group.Sum(pair => pair.Orders),
                BestSource = group.OrderByDescending(pair => pair.Orders).ThenBy(pair => pair.SourceId).First().SourceId
            }).OrderByDescending(pair => pair.Orders).ThenBy(pair => pair.ProductId).ToArray();

        var availableById = available.ToDictionary(candidate => candidate.Product.Id);
        var result = new List<RecommendedProduct>(take);
        var selected = new HashSet<int>();
        void Add(RecommendedProduct entry)
        {
            if (result.Count < take && selected.Add(entry.Product.Id)) result.Add(entry);
        }
        void AddPairs(int limit)
        {
            foreach (var pair in byCandidate)
            {
                if (result.Count >= limit) break;
                if (!availableById.TryGetValue(pair.ProductId, out var candidate)) continue;
                var variantId = PreferredVariant(purchases, pair.BestSource, candidate);
                Add(snapshot.Recommend(candidate, "bought_together",
                    "Thường mua cùng " + snapshot.Products[pair.BestSource].Product.Name, variantId));
            }
        }

        var lowPrice = available.Where(candidate => candidate.Price <= 150_000m)
            .OrderBy(candidate => candidate.Price).FirstOrDefault();
        var gift = cart.Any(candidate => candidate.Gift) ? null : available.FirstOrDefault(candidate => candidate.Gift);
        var reserved = (lowPrice is null ? 0 : 1) + (gift is null || gift == lowPrice ? 0 : 1);
        AddPairs(Math.Max(0, take - reserved));
        if (available.Where(candidate => candidate.Price <= 150_000m && !selected.Contains(candidate.Product.Id))
                .OrderBy(candidate => candidate.Price).FirstOrDefault() is { } affordable)
            Add(snapshot.Recommend(affordable, "low_price",
                affordable.Product.Variants.Any(variant => variant.Stock > 0 &&
                    variant.Price <= 150_000m && variant.Name.Contains("du lịch", StringComparison.OrdinalIgnoreCase))
                    ? "Size du lịch · giá nhẹ" : "Giá nhẹ"));
        if (gift is not null && !result.Any(entry => availableById[entry.Product.Id].Gift))
            Add(snapshot.Recommend(gift, "gift", "Làm quà tặng"));
        AddPairs(take);

        foreach (var candidate in available.Where(candidate => candidate.ScentGroupId == cart[0].ScentGroupId))
            Add(snapshot.Recommend(candidate, "same_scent", "Cùng nhóm " + candidate.Product.ScentGroup));
        foreach (var candidate in available)
            Add(snapshot.Fallback(candidate));
        return result;
    }

    private async Task<CatalogSnapshot> LoadCatalogAsync(CancellationToken ct)
    {
        var rows = await db.Products.AsNoTracking()
            .Where(product => product.IsActive && product.Category.IsActive)
            .Select(product => new { product.ProductId, product.CategoryId, product.ScentGroupId, product.CreatedAt })
            .ToDictionaryAsync(product => product.ProductId, ct);
        var products = await catalog.GetActiveProductsAsync(rows.Keys.ToArray(), ct);
        var ids = products.Select(product => product.Id).ToArray();
        var ratings = await db.ProductReviews.AsNoTracking()
            .Where(review => review.DeletedAt == null && ids.Contains(review.ProductId))
            .GroupBy(review => review.ProductId)
            .Select(group => new { ProductId = group.Key, Rating = group.Average(review => (decimal)review.Rating) })
            .ToDictionaryAsync(row => row.ProductId, row => row.Rating, ct);
        var ranking = await bestSellers.GetRankingAsync(90, ct);
        var mapped = products.Where(product => rows.ContainsKey(product.Id)).Select(product =>
        {
            var row = rows[product.Id];
            return new Candidate(product, row.CategoryId, row.ScentGroupId, row.CreatedAt,
                ratings.TryGetValue(product.Id, out var rating) ? rating : null);
        }).ToDictionary(candidate => candidate.Product.Id);
        return new CatalogSnapshot(mapped, ranking.ToDictionary(item => item.ProductId));
    }

    private async Task<BoughtTogetherResult> BoughtTogetherAsync(CatalogSnapshot snapshot, Candidate current, CancellationToken ct)
    {
        if (!current.Available) return BoughtTogetherResult.Empty;
        var id = current.Product.Id;
        var pairs = (await cache.GetOrCreateAsync(("catalog-copurchases", id), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return await ReadCoPurchasesAsync([id], ct);
        }))!;
        var available = snapshot.RankedAvailable.Where(candidate => candidate.Product.Id != id).ToArray();
        var byId = available.ToDictionary(candidate => candidate.Product.Id);
        var results = pairs.Products.Where(pair => pair.Orders >= 2 && byId.ContainsKey(pair.ProductId))
            .OrderByDescending(pair => pair.Orders).ThenBy(pair => pair.ProductId).Take(2)
            .Select(pair =>
            {
                var candidate = byId[pair.ProductId];
                return snapshot.Recommend(candidate, "bought_together", "Thường mua cùng " + current.Product.Name,
                    PreferredVariant(pairs, id, candidate));
            }).ToList();

        var basedOnOrders = results.Count > 0;
        var used = results.Select(entry => entry.Product.Id).ToHashSet();
        foreach (var candidate in available.Where(candidate => candidate.ScentGroupId != current.ScentGroupId).Concat(available))
        {
            if (results.Count == 2) break;
            if (used.Add(candidate.Product.Id)) results.Add(snapshot.Fallback(candidate));
        }
        return new BoughtTogetherResult(current.Product, results, basedOnOrders);
    }

    private static int? PreferredVariant(CoPurchases purchases, int sourceId, Candidate candidate)
    {
        var available = candidate.Product.Variants.Where(variant => variant.IsActive && variant.Stock > 0)
            .Select(variant => variant.Id).ToHashSet();
        return purchases.Variants.Where(pair => pair.SourceId == sourceId && pair.ProductId == candidate.Product.Id &&
                available.Contains(pair.VariantId))
            .OrderByDescending(pair => pair.Orders).ThenBy(pair => pair.VariantId)
            .Select(pair => (int?)pair.VariantId).FirstOrDefault();
    }

    private IReadOnlyList<RecommendedProduct> Related(CatalogSnapshot snapshot, Candidate current,
        HashSet<int> boughtIds, int take)
    {
        var available = snapshot.RankedAvailable.Where(candidate => candidate.Product.Id != current.Product.Id).ToArray();
        var preferred = available.Where(candidate => !boughtIds.Contains(candidate.Product.Id)).ToArray();
        if (preferred.Length < Math.Min(4, take))
            preferred = preferred.Concat(available.Where(candidate => boughtIds.Contains(candidate.Product.Id))).ToArray();
        // Each candidate receives the first applicable reason, in priority order.
        var fresh = preferred.Select(candidate =>
        {
            if (candidate.ScentGroupId == current.ScentGroupId)
                return snapshot.Recommend(candidate, "same_scent", "Cùng nhóm hương");
            if (candidate.Price >= current.Price * .75m && candidate.Price <= current.Price * 1.25m)
                return snapshot.Recommend(candidate, "similar_price", "Giá tương tự");
            if (!current.Gift && candidate.Gift)
                return snapshot.Recommend(candidate, "gift", "Quà tặng");
            return snapshot.Fallback(candidate);
        }).OrderBy(entry => entry.ReasonCode switch
        {
            "same_scent" => 0, "similar_price" => 1, "gift" => 2, _ => 3
        }).ToArray();

        // Remember the ordered IDs and their reasons, without retaining stale
        // prices or stock. Revalidate against the current catalog before use.
        var key = ("catalog-related", current.Product.Id);
        var cached = cache.GetOrCreate(key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return fresh.Take(take).Select(item => new RelatedChoice(item.Product.Id, item.ReasonCode)).ToArray();
        }) ?? [];
        var byId = fresh.ToDictionary(entry => entry.Product.Id);
        return cached.Where(item => byId.TryGetValue(item.ProductId, out var product) && product.ReasonCode == item.ReasonCode)
            .Select(item => byId[item.ProductId]).Concat(fresh).DistinctBy(entry => entry.Product.Id)
            .Take(take).ToArray();
    }

    private async Task<CoPurchases> ReadCoPurchasesAsync(int[] sourceIds, CancellationToken ct)
    {
        var completed = bestSellers.CompletedLines(180);
        var sourceOrders = completed.Where(line => sourceIds.Contains(line.Variant.ProductId))
            .Select(line => new { SourceId = line.Variant.ProductId, line.OrderId }).Distinct();
        var pairs = from source in sourceOrders
                    join line in completed on source.OrderId equals line.OrderId
                    where !sourceIds.Contains(line.Variant.ProductId)
                    select new { source.SourceId, line.Variant.ProductId, line.VariantId, line.OrderId };

        // Count distinct orders so multiple promotion lines or variants of one
        // product in the same order do not inflate its co-purchase score.
        var products = await pairs.GroupBy(pair => new { pair.SourceId, pair.ProductId })
            .Where(group => group.Select(pair => pair.OrderId).Distinct().Count() >= 2)
            .Select(group => new ProductPair(group.Key.SourceId, group.Key.ProductId,
                group.Select(pair => pair.OrderId).Distinct().Count())).ToArrayAsync(ct);
        var variants = await pairs.GroupBy(pair => new { pair.SourceId, pair.ProductId, pair.VariantId })
            .Select(group => new VariantPair(group.Key.SourceId, group.Key.ProductId, group.Key.VariantId,
                group.Select(pair => pair.OrderId).Distinct().Count())).ToArrayAsync(ct);
        return new CoPurchases(products, variants);
    }
}
