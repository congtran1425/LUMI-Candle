using System.Text.Json.Serialization;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Promotions;

public sealed record PromotionItemInput(int VariantId, [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] decimal SalePrice, int? QuantityLimit, int? PerCustomerLimit);

public sealed record PromotionInput(string? Name, string? Kind, string? Scope, decimal? AllProductsPercent,
    int? AllProductsQuantityLimit, int? AllProductsPerCustomerLimit, DateTimeOffset StartsAt, DateTimeOffset? EndsAt,
    bool IsActive, string? RowVersion, IReadOnlyList<PromotionItemInput>? Items);

public sealed record PromotionToggle(bool IsActive, string? RowVersion);

public sealed class PromotionValidationException(IReadOnlyDictionary<string, string> errors)
    : InvalidOperationException("Vui lòng kiểm tra thông tin chương trình.")
{
    public IReadOnlyDictionary<string, string> Errors { get; } = errors;
}

public sealed class AdminPromotionService(ApplicationDbContext db, ProductImageStore images, TimeProvider clock)
{
    public async Task<object> ListAsync(string? status, string? kind, string? query, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var campaigns = await db.Promotions.AsNoTracking().Include(campaign => campaign.Items)
            .OrderByDescending(campaign => campaign.StartsAt).ThenByDescending(campaign => campaign.PromotionId)
            .ToListAsync(ct);
        var variants = await LoadVariantsAsync(ct);
        var activeVariants = variants.Where(row => row.IsActive).ToArray();
        var totals = await RealLines().GroupBy(line => line.PromotionId).Select(group => new
        {
            Id = group.Key,
            Units = group.Sum(line => (long)line.Quantity),
            Units30Days = group.Sum(line => line.Order.OrderDate >= now.AddDays(-30) ? (long)line.Quantity : 0),
            Revenue = group.Sum(line => line.Order.Status == OrderStatuses.Completed ? line.LineTotal : 0)
        }).ToListAsync(ct);
        var rows = campaigns.Select(campaign =>
        {
            var applies = variants.Where(variant => campaign.Scope == PromotionScopes.AllProducts
                ? variant.IsActive : campaign.Items.Any(item => item.VariantId == variant.Id)).ToArray();
            var active = applies.Where(variant => variant.IsActive).ToArray();
            var offers = active.Select(variant => (variant, offer: PricingService.OfferFor(campaign, variant.Id, variant.Price)))
                .Where(pair => pair.offer is not null).ToArray();
            var discounts = offers.Select(pair => PricingService.DiscountPercent(pair.variant.Price, pair.offer!.Price)).ToArray();
            var recorded = totals.Find(total => total.Id == campaign.PromotionId);
            var products = applies.GroupBy(variant => variant.ProductId).Select(group => group.First()).ToArray();
            var rowStatus = Status(campaign, now);
            return new
            {
                campaign.PromotionId, campaign.Name, campaign.Kind, campaign.Scope, campaign.StartsAt, campaign.EndsAt,
                campaign.IsActive, campaign.RowVersion, Status = rowStatus,
                ProductCount = products.Length,
                ProductImages = products.Where(row => row.Image is not null).Take(4).Select(row => row.Image).ToArray(),
                ProductNames = products.Select(row => row.ProductName).ToArray(),
                ActiveProductIds = offers.Select(pair => pair.variant.ProductId).Distinct().ToArray(),
                MinimumDiscount = discounts.Length > 0 ? discounts.Min() : 0,
                MaximumDiscount = discounts.Length > 0 ? discounts.Max() : 0,
                SoldQuantity = recorded?.Units ?? 0,
                QuantityLimit = campaign.Kind == PromotionKinds.Flash
                    ? offers.Sum(pair => (long)(pair.offer!.QuantityLimit ?? 0)) : (long?)null
            };
        }).ToArray();

        var matched = rows.Where(row =>
            (string.IsNullOrEmpty(kind) || row.Kind == kind) &&
            (string.IsNullOrWhiteSpace(query) || row.Name.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
                row.ProductNames.Any(name => name.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase)))).ToArray();
        return new
        {
            Rows = matched.Where(row => string.IsNullOrEmpty(status) || row.Status == status),
            Counts = matched.GroupBy(row => row.Status).ToDictionary(group => group.Key, group => group.Count()),
            Total = matched.Length,
            Stats = new
            {
                Active = rows.Count(row => row.Status == "running"),
                Products = rows.Where(row => row.Status == "running").SelectMany(row => row.ActiveProductIds).Distinct().Count(),
                Units30Days = totals.Sum(total => total.Units30Days),
                Revenue = totals.Sum(total => total.Revenue),
                CatalogProducts = activeVariants.Select(row => row.ProductId).Distinct().Count()
            }
        };
    }

    public async Task<object> DetailsAsync(int id, CancellationToken ct)
    {
        var campaign = await db.Promotions.AsNoTracking().Include(campaign => campaign.Items)
            .SingleOrDefaultAsync(campaign => campaign.PromotionId == id, ct) ?? throw new KeyNotFoundException();
        var byId = (await LoadVariantsAsync(ct)).ToDictionary(variant => variant.Id);
        var counts = await RealLines().Where(line => line.PromotionId == id)
            .GroupBy(line => line.VariantId).ToDictionaryAsync(group => group.Key, group => group.Sum(line => (long)line.Quantity), ct);
        return new
        {
            campaign.PromotionId, campaign.Name, campaign.Kind, campaign.Scope, campaign.IsActive, campaign.RowVersion,
            campaign.AllProductsPercent, campaign.AllProductsQuantityLimit, campaign.AllProductsPerCustomerLimit,
            campaign.StartsAt, campaign.EndsAt,
            Items = campaign.Items.Where(item => byId.ContainsKey(item.VariantId)).Select(item => new
            {
                item.VariantId, SalePrice = item.SalePrice.ToString("0", System.Globalization.CultureInfo.InvariantCulture), item.QuantityLimit, item.PerCustomerLimit,
                SoldQuantity = counts.GetValueOrDefault(item.VariantId), Variant = byId[item.VariantId]
            })
        };
    }

    public async Task<object> VariantsAsync(string? query, int? categoryId, int? scentGroupId, int? excludePromotionId,
        DateTimeOffset? startsAt, DateTimeOffset? endsAt, string? kind, CancellationToken ct)
    {
        var rows = await LoadVariantsAsync(ct);
        var existing = startsAt is null ? [] : await OverlapsAsync(excludePromotionId,
            startsAt.Value.UtcDateTime, endsAt?.UtcDateTime, ct);
        return new
        {
            Categories = rows.GroupBy(row => row.CategoryId).Select(group => new { Id = group.Key, Name = group.First().Category }),
            ScentGroups = rows.GroupBy(row => row.ScentGroupId).Select(group => new { Id = group.Key, Name = group.First().ScentGroup }),
            Rows = rows.Where(row => (!categoryId.HasValue || row.CategoryId == categoryId) &&
                (!scentGroupId.HasValue || row.ScentGroupId == scentGroupId) &&
                (string.IsNullOrWhiteSpace(query) || row.ProductName.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
                    row.Sku.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)))
                .Select(variant => new
                {
                    Variant = variant,
                    Overlap = existing.Where(campaign => Covers(campaign, variant.Id))
                        .Select(campaign => new { campaign.Name, campaign.Kind, Conflict = SameLayer(campaign.Kind, kind) })
                })
        };
    }

    public async Task ValidateAsync(int? id, PromotionInput input, CancellationToken ct)
    {
        var campaign = id.HasValue
            ? await db.Promotions.AsNoTracking().Include(promotion => promotion.Items)
                .SingleOrDefaultAsync(promotion => promotion.PromotionId == id, ct) ?? throw new KeyNotFoundException()
            : null;
        await ValidateCandidateAsync(Build(input), campaign, ct);
    }

    public async Task<int> SaveAsync(int? id, PromotionInput input, CancellationToken ct)
    {
        var candidate = Build(input);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await PricingService.LockAsync(db, ct);
        var campaign = id.HasValue
            ? await db.Promotions.Include(promotion => promotion.Items)
                .SingleOrDefaultAsync(promotion => promotion.PromotionId == id, ct) ?? throw new KeyNotFoundException()
            : null;

        if (campaign is not null)
            EnsureVersion(campaign, input.RowVersion);

        await ValidateCandidateAsync(candidate, campaign, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (campaign is null)
        {
            campaign = candidate;
            campaign.CreatedAt = now;
            db.Promotions.Add(campaign);
        }
        else
        {
            campaign.Name = candidate.Name;
            campaign.Kind = candidate.Kind;
            campaign.Scope = candidate.Scope;
            campaign.AllProductsPercent = candidate.AllProductsPercent;
            campaign.AllProductsQuantityLimit = candidate.AllProductsQuantityLimit;
            campaign.AllProductsPerCustomerLimit = candidate.AllProductsPerCustomerLimit;
            campaign.StartsAt = candidate.StartsAt;
            campaign.EndsAt = candidate.EndsAt;
            campaign.IsActive = candidate.IsActive;
            var incoming = candidate.Items.ToDictionary(item => item.VariantId);
            foreach (var item in campaign.Items.ToArray())
            {
                if (!incoming.Remove(item.VariantId, out var next))
                {
                    db.PromotionItems.Remove(item);
                    continue;
                }

                item.SalePrice = next.SalePrice;
                item.QuantityLimit = next.QuantityLimit;
                item.PerCustomerLimit = next.PerCustomerLimit;
            }
            foreach (var item in incoming.Values)
                campaign.Items.Add(item);
        }
        campaign.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return campaign.PromotionId;
    }

    public async Task<int> ToggleAsync(int id, PromotionToggle input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await PricingService.LockAsync(db, ct);
        var campaign = await db.Promotions.Include(promotion => promotion.Items)
            .SingleOrDefaultAsync(promotion => promotion.PromotionId == id, ct) ?? throw new KeyNotFoundException();
        EnsureVersion(campaign, input.RowVersion);
        if (input.IsActive)
        {
            campaign.IsActive = true;
            await ValidateCandidateAsync(campaign, campaign, ct);
        }
        else
            campaign.IsActive = false;

        campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    public async Task<int> DuplicateAsync(int id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await PricingService.LockAsync(db, ct);
        var existing = await db.Promotions.AsNoTracking().Include(promotion => promotion.Items)
            .SingleOrDefaultAsync(promotion => promotion.PromotionId == id, ct) ?? throw new KeyNotFoundException();
        const string suffix = " (bản sao)";
        var name = existing.Name[..Math.Min(existing.Name.Length, 120 - suffix.Length)] + suffix;
        var now = clock.GetUtcNow().UtcDateTime;
        var copy = new Promotion
        {
            Name = name, Kind = existing.Kind, Scope = existing.Scope,
            StartsAt = existing.StartsAt, EndsAt = existing.EndsAt,
            AllProductsPercent = existing.AllProductsPercent, AllProductsQuantityLimit = existing.AllProductsQuantityLimit,
            AllProductsPerCustomerLimit = existing.AllProductsPerCustomerLimit,
            CreatedAt = now, UpdatedAt = now,
            Items = existing.Items.Select(item => new PromotionItem
            {
                VariantId = item.VariantId, SalePrice = item.SalePrice,
                QuantityLimit = item.QuantityLimit, PerCustomerLimit = item.PerCustomerLimit
            }).ToList()
        };
        db.Promotions.Add(copy);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return copy.PromotionId;
    }

    private static Promotion Build(PromotionInput input)
    {
        var errors = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 120)
            errors["name"] = "Nhập tên chương trình, tối đa 120 ký tự.";
        if (input.Kind is not (PromotionKinds.Normal or PromotionKinds.Seasonal or PromotionKinds.Flash))
            errors["kind"] = "Chọn loại chương trình.";
        if (input.Scope is not (PromotionScopes.Selected or PromotionScopes.AllProducts))
            errors["scope"] = "Chọn phạm vi sản phẩm.";
        if (input.StartsAt == default)
            errors["startsAt"] = "Chọn thời điểm bắt đầu.";
        if (input.EndsAt <= input.StartsAt || input.EndsAt is null && input.Kind != PromotionKinds.Normal)
            errors["endsAt"] = "Chọn thời điểm kết thúc sau thời điểm bắt đầu.";

        var allProducts = input.Scope == PromotionScopes.AllProducts;
        var flash = input.Kind == PromotionKinds.Flash;
        if (allProducts)
        {
            if (input.AllProductsPercent is not (>= 1 and <= 90) || input.AllProductsPercent != decimal.Round(input.AllProductsPercent ?? 0, 2))
                errors["allProductsPercent"] = "Nhập mức giảm từ 1 đến 90%, tối đa 2 chữ số thập phân.";
            if (flash && input.AllProductsQuantityLimit is not > 0)
                errors["allProductsQuantityLimit"] = "Nhập số suất từ 1 trở lên cho mỗi biến thể.";
            if (input.AllProductsPerCustomerLimit is <= 0)
                errors["allProductsPerCustomerLimit"] = "Nhập giới hạn từ 1 trở lên.";
        }
        else
        {
            if (input.Items is not { Count: > 0 and <= 1000 } || input.Items.Any(item => item is null))
                errors["items"] = "Chọn ít nhất một và tối đa 1.000 biến thể.";
            else if (input.Items.Select(item => item.VariantId).Distinct().Count() != input.Items.Count)
                errors["items"] = "Một biến thể chỉ được chọn một lần.";
            else
                foreach (var item in input.Items)
                {
                    if (item.VariantId <= 0 || item.SalePrice <= 0 || !DatabaseMoney.IsWholeVnd(item.SalePrice))
                        errors[$"variant.{item.VariantId}"] = "Nhập giá sau giảm là số đồng nguyên lớn hơn 0.";
                    else if (flash && item.QuantityLimit is not > 0 || item.PerCustomerLimit is <= 0)
                        errors[$"variant.{item.VariantId}"] = "Nhập số suất và giới hạn từ 1 trở lên.";
                }
        }
        if (errors.Count != 0)
            throw new PromotionValidationException(errors);
        return new Promotion
        {
            Name = input.Name!.Trim(), Kind = input.Kind!, Scope = input.Scope!,
            StartsAt = input.StartsAt.UtcDateTime, EndsAt = input.EndsAt?.UtcDateTime, IsActive = input.IsActive,
            AllProductsPercent = allProducts ? input.AllProductsPercent : null,
            AllProductsQuantityLimit = allProducts && flash ? input.AllProductsQuantityLimit : null,
            AllProductsPerCustomerLimit = allProducts ? input.AllProductsPerCustomerLimit : null,
            Items = allProducts ? [] : input.Items!.Select(item => new PromotionItem
            {
                VariantId = item.VariantId, SalePrice = item.SalePrice,
                QuantityLimit = flash ? item.QuantityLimit : null, PerCustomerLimit = item.PerCustomerLimit
            }).ToList()
        };
    }

    private async Task ValidateCandidateAsync(Promotion candidate, Promotion? previous, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        var variants = await LoadVariantsAsync(ct);
        var byId = variants.ToDictionary(variant => variant.Id);
        var previousItems = previous?.Items.ToDictionary(item => item.VariantId) ?? [];
        foreach (var item in candidate.Items)
        {
            if (!byId.TryGetValue(item.VariantId, out var variant) ||
                (!previousItems.ContainsKey(item.VariantId) && (!variant.IsActive || variant.Stock == 0)))
                errors[$"variant.{item.VariantId}"] = "Biến thể không còn khả dụng.";
            else if (item.SalePrice >= variant.Price)
                errors[$"variant.{item.VariantId}"] = "Giá sau giảm phải thấp hơn giá gốc.";
        }
        if (previous is not null)
        {
            var recorded = await db.OrderItems.AsNoTracking().Where(line => line.PromotionId == previous.PromotionId)
                .Select(line => line.VariantId).Distinct().ToListAsync(ct);
            if (recorded.Count > 0 && (previous.Kind != candidate.Kind || previous.Scope != candidate.Scope))
                errors["kind"] = "Chương trình đã có đơn hàng. Không thể đổi loại hoặc phạm vi.";
            if (candidate.Scope == PromotionScopes.Selected)
                foreach (var variant in recorded.Where(id => !candidate.Items.Any(item => item.VariantId == id)))
                    errors[$"variant.{variant}"] = "Không thể gỡ biến thể đã có đơn hàng.";

            if (candidate.Kind == PromotionKinds.Flash)
            {
                var sold = await RealLines().Where(line => line.PromotionId == previous.PromotionId)
                    .GroupBy(line => line.VariantId)
                    .ToDictionaryAsync(group => group.Key, group => group.Sum(line => (long)line.Quantity), ct);
                if (candidate.Scope == PromotionScopes.AllProducts && sold.Values.Any(quantity => quantity > candidate.AllProductsQuantityLimit))
                    errors["allProductsQuantityLimit"] = "Số suất của mỗi biến thể phải bằng hoặc lớn hơn số đã bán.";
                foreach (var item in candidate.Items.Where(item => sold.GetValueOrDefault(item.VariantId) > item.QuantityLimit))
                    errors[$"variant.{item.VariantId}"] = "Số suất phải bằng hoặc lớn hơn số đã bán.";
            }
        }

        if (candidate.IsActive)
        {
            var existing = await OverlapsAsync(previous?.PromotionId, candidate.StartsAt, candidate.EndsAt, ct);
            foreach (var other in existing)
            {
                if (candidate.Scope == PromotionScopes.AllProducts && other.Scope == PromotionScopes.AllProducts)
                {
                    if (SameLayer(candidate.Kind, other.Kind))
                        errors["scope"] = $"Trùng thời gian với chương trình “{other.Name}” áp dụng toàn bộ danh mục.";
                    else
                    {
                        var flash = candidate.Kind == PromotionKinds.Flash ? candidate : other;
                        var basis = candidate.Kind == PromotionKinds.Flash ? other : candidate;
                        if (flash.AllProductsPercent <= basis.AllProductsPercent)
                            errors["allProductsPercent"] = $"Mức giảm Flash Sale phải cao hơn mức giảm của “{basis.Name}”.";
                    }
                }
                foreach (var variant in variants.Where(row => Covers(candidate, row.Id) && Covers(other, row.Id)))
                {
                    string? error = null;
                    if (SameLayer(candidate.Kind, other.Kind))
                        error = $"{variant.ProductName} · {variant.Name} trùng thời gian với “{other.Name}”.";
                    else if (PricingService.OfferFor(candidate, variant.Id, variant.Price) is { } left &&
                             PricingService.OfferFor(other, variant.Id, variant.Price) is { } right)
                    {
                        var flash = candidate.Kind == PromotionKinds.Flash ? left : right;
                        var basis = candidate.Kind == PromotionKinds.Flash ? right : left;
                        if (flash.Price >= basis.Price)
                            error = $"Giá Flash Sale phải thấp hơn {CustomerCatalog.FormatPrice(basis.Price)} của “{basis.Promotion.Name}”.";
                    }
                    if (error is not null)
                        errors.TryAdd(candidate.Scope == PromotionScopes.Selected ? $"variant.{variant.Id}" : "scope", error);
                }
            }
        }
        if (errors.Count > 0)
            throw new PromotionValidationException(errors);
    }

    private static void EnsureVersion(Promotion campaign, string? rowVersion)
    {
        if (rowVersion is null || Convert.ToBase64String(campaign.RowVersion) != rowVersion)
            throw new DbUpdateConcurrencyException();
    }

    private static string Status(Promotion campaign, DateTime now) => !campaign.IsActive ? "disabled" :
        campaign.EndsAt <= now ? "ended" : campaign.StartsAt > now ? "upcoming" : "running";

    private static bool Covers(Promotion campaign, int variantId) => campaign.Scope == PromotionScopes.AllProducts ||
        campaign.Items.Any(item => item.VariantId == variantId);

    private static bool SameLayer(string first, string? second) =>
        (first == PromotionKinds.Flash) == (second == PromotionKinds.Flash);

    private Task<List<Promotion>> OverlapsAsync(int? excludedId, DateTime start, DateTime? end, CancellationToken ct) =>
        db.Promotions.AsNoTracking().Where(campaign => campaign.PromotionId != excludedId && campaign.IsActive &&
            (campaign.EndsAt == null || campaign.EndsAt > start) && (end == null || campaign.StartsAt < end))
            .Include(campaign => campaign.Items).ToListAsync(ct);

    private IQueryable<OrderItem> RealLines() => db.OrderItems.AsNoTracking().Where(line =>
        line.PromotionId.HasValue && line.Order.PaymentMethod == OrderPaymentMethods.Cod &&
        line.Order.Status != OrderStatuses.Cancelled);

    private async Task<VariantRow[]> LoadVariantsAsync(CancellationToken ct) =>
        (await db.ProductVariants.AsNoTracking().Include(variant => variant.Product).ThenInclude(product => product.Category)
            .Include(variant => variant.Product.ScentGroup)
            .OrderBy(variant => variant.Product.Name).ThenBy(variant => variant.Name).ToListAsync(ct))
        .Select(variant => new VariantRow(variant.VariantId, variant.ProductId, variant.Product.Name, variant.Product.SKU,
            variant.Name, variant.Price, variant.Stock, variant.IsActive && variant.Product.IsActive,
            variant.Product.CategoryId, variant.Product.Category.Name, variant.Product.ScentGroupId, variant.Product.ScentGroup.Name,
            images.ResolveVariant(variant.Product.SKU, variant))).ToArray();

    private sealed record VariantRow(int Id, int ProductId, string ProductName, string Sku, string Name,
        [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] decimal Price,
        int Stock, bool IsActive, int CategoryId, string Category, int ScentGroupId, string ScentGroup, string? Image);
}
