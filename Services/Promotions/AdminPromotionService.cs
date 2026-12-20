using System.Text.Json.Serialization;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Promotions;

public sealed record PromotionItemInput(int VariantId, [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] decimal SalePrice, decimal? QuantityLimit, decimal? PerCustomerLimit);

public sealed record PromotionInput(string? Name, string? Kind, string? Scope, decimal? AllProductsPercent,
    decimal? AllProductsQuantityLimit, decimal? AllProductsPerCustomerLimit, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    bool IsActive, string? RowVersion, IReadOnlyList<PromotionItemInput>? Items);

public sealed record PromotionToggle(bool IsActive, string? RowVersion);

public sealed class PromotionValidationException(IReadOnlyDictionary<string, string> errors)
    : InvalidOperationException("Vui lòng kiểm tra thông tin chương trình.")
{
    public IReadOnlyDictionary<string, string> Errors { get; } = errors;
}

public sealed class AdminPromotionService(ApplicationDbContext db, ProductImageStore images, TimeProvider clock)
{
    private static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(15);
    private const string EndedMessage = "Chương trình đã kết thúc. Hãy nhân bản để chạy lại.";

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
                QuantityLimit = TotalQuota(campaign, offers.Length)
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
            StartsAt = DateTime.SpecifyKind(campaign.StartsAt, DateTimeKind.Utc),
            EndsAt = campaign.EndsAt is DateTime end ? DateTime.SpecifyKind(end, DateTimeKind.Utc) : (DateTime?)null,
            Status = Status(campaign, clock.GetUtcNow().UtcDateTime),
            HasOrders = await db.OrderItems.AnyAsync(line => line.PromotionId == id, ct),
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
        var candidate = Build(input, campaign, clock.GetUtcNow().UtcDateTime);
        await ValidateCandidateAsync(candidate, campaign, ct);
    }

    public async Task<int> SaveAsync(int? id, PromotionInput input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await PricingService.LockAsync(db, ct);
        var campaign = id.HasValue
            ? await db.Promotions.Include(promotion => promotion.Items)
                .SingleOrDefaultAsync(promotion => promotion.PromotionId == id, ct) ?? throw new KeyNotFoundException()
            : null;

        if (campaign is not null)
            EnsureVersion(campaign, input.RowVersion);

        var now = clock.GetUtcNow().UtcDateTime;
        var candidate = Build(input, campaign, now);
        await ValidateCandidateAsync(candidate, campaign, ct);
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
            // An item-only edit must also invalidate the campaign's concurrency token.
            db.Entry(campaign).Property(row => row.UpdatedAt).IsModified = true;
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
        var now = clock.GetUtcNow().UtcDateTime;
        if (input.IsActive)
        {
            var current = new PromotionInput(campaign.Name, campaign.Kind, campaign.Scope, campaign.AllProductsPercent,
                campaign.AllProductsQuantityLimit, campaign.AllProductsPerCustomerLimit,
                DateTime.SpecifyKind(campaign.StartsAt, DateTimeKind.Utc),
                campaign.EndsAt is DateTime end ? DateTime.SpecifyKind(end, DateTimeKind.Utc) : (DateTimeOffset?)null,
                true, input.RowVersion, campaign.Items.Select(item =>
                    new PromotionItemInput(item.VariantId, item.SalePrice, item.QuantityLimit, item.PerCustomerLimit)).ToArray());
            await ValidateCandidateAsync(Build(current, campaign, now), campaign, ct);
        }
        else
            EnsureEditable(campaign, now);

        campaign.IsActive = input.IsActive;
        campaign.UpdatedAt = now;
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
        var startsAt = now.Date.AddDays(1).AddHours(now.Hour).AddMinutes(now.Minute);
        DateTime? endsAt = null;
        if (existing.EndsAt is DateTime end)
        {
            var duration = end - existing.StartsAt;
            var ticks = Math.Clamp(duration.Ticks, MinimumDuration.Ticks, (DateTime.MaxValue - startsAt).Ticks);
            endsAt = startsAt.AddTicks(ticks);
        }
        var copy = new Promotion
        {
            Name = name, Kind = existing.Kind, Scope = existing.Scope,
            StartsAt = startsAt, EndsAt = endsAt, IsActive = false,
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

    private static Promotion Build(PromotionInput input, Promotion? previous, DateTime now)
    {
        EnsureEditable(previous, now);
        var errors = new Dictionary<string, string>();
        var name = input.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 120)
            errors["name"] = "Nhập tên chương trình, tối đa 120 ký tự.";
        if (input.Kind is not (PromotionKinds.Normal or PromotionKinds.Seasonal or PromotionKinds.Flash))
            errors["kind"] = "Chọn loại chương trình.";
        if (input.Scope is not (PromotionScopes.Selected or PromotionScopes.AllProducts))
            errors["scope"] = "Chọn phạm vi sản phẩm.";
        ValidateSchedule(input.StartsAt?.UtcDateTime, input.EndsAt?.UtcDateTime, input.Kind, previous, now, errors);

        var allProducts = input.Scope == PromotionScopes.AllProducts;
        var flash = input.Kind == PromotionKinds.Flash;
        if (allProducts)
        {
            ValidatePercent(input.AllProductsPercent, errors);
            ValidateLimits(flash ? input.AllProductsQuantityLimit : null, input.AllProductsPerCustomerLimit,
                "allProductsQuantityLimit", "allProductsPerCustomerLimit", errors);
        }
        else
        {
            if (input.Items is null or { Count: 0 })
                errors["items"] = "Hãy thêm ít nhất 1 sản phẩm.";
            else if (input.Items.Count > 1000 || input.Items.Any(item => item is null))
                errors["items"] = "Chọn tối đa 1.000 biến thể hợp lệ.";
            else if (input.Items.Select(item => item.VariantId).Distinct().Count() != input.Items.Count)
                errors["items"] = "Một biến thể chỉ được chọn một lần.";
            else
                foreach (var item in input.Items)
                {
                    if (item.VariantId <= 0 || item.SalePrice <= 0 || !DatabaseMoney.IsWholeVnd(item.SalePrice))
                        errors[$"variant.{item.VariantId}.salePrice"] = "Nhập giá sau giảm là số đồng nguyên lớn hơn 0.";
                    ValidateLimits(flash ? item.QuantityLimit : null, item.PerCustomerLimit,
                        $"variant.{item.VariantId}.quantityLimit", $"variant.{item.VariantId}.perCustomerLimit", errors);
                }
        }
        if (errors.Count != 0)
            throw new PromotionValidationException(errors);
        return new Promotion
        {
            Name = name!, Kind = input.Kind!, Scope = input.Scope!,
            StartsAt = input.StartsAt!.Value.UtcDateTime, EndsAt = input.EndsAt?.UtcDateTime, IsActive = input.IsActive,
            AllProductsPercent = allProducts ? input.AllProductsPercent : null,
            AllProductsQuantityLimit = allProducts && flash ? (int?)input.AllProductsQuantityLimit : null,
            AllProductsPerCustomerLimit = allProducts ? (int?)input.AllProductsPerCustomerLimit : null,
            Items = allProducts ? [] : input.Items!.Select(item => new PromotionItem
            {
                VariantId = item.VariantId, SalePrice = item.SalePrice,
                QuantityLimit = flash ? (int?)item.QuantityLimit : null, PerCustomerLimit = (int?)item.PerCustomerLimit
            }).ToList()
        };
    }

    private static void EnsureEditable(Promotion? previous, DateTime now)
    {
        if (previous?.EndsAt <= now)
            throw new PromotionValidationException(new Dictionary<string, string> { ["endsAt"] = EndedMessage });
    }

    private static void ValidateSchedule(DateTime? start, DateTime? end, string? kind, Promotion? previous,
        DateTime now, Dictionary<string, string> errors)
    {
        if (start is null)
            errors["startsAt"] = "Chọn thời điểm bắt đầu.";
        else if (previous is { IsActive: true } && previous.StartsAt <= now && start != previous.StartsAt)
            errors["startsAt"] = "Chương trình đang chạy, không đổi được thời gian bắt đầu.";
        else if (start != previous?.StartsAt && start < now.AddMinutes(-5))
            errors["startsAt"] = "Thời gian bắt đầu phải từ bây giờ trở đi.";

        if (end is null && kind != PromotionKinds.Normal)
            errors["endsAt"] = "Chọn thời điểm kết thúc.";
        else if (end <= now || end <= start)
            errors["endsAt"] = "Thời gian kết thúc phải sau thời gian bắt đầu và sau thời điểm hiện tại.";
        else if (end - start < MinimumDuration)
            errors["endsAt"] = "Chương trình phải kéo dài ít nhất 15 phút.";
    }

    private static void ValidatePercent(decimal? percent, Dictionary<string, string> errors)
    {
        if (percent is not (>= 1 and <= 90) || percent != decimal.Truncate(percent.Value))
            errors["allProductsPercent"] = "Mức giảm phải là số nguyên từ 1 đến 90%.";
    }

    private static void ValidateLimits(decimal? quota, decimal? customer, string quotaKey, string customerKey,
        Dictionary<string, string> errors)
    {
        static bool IsValid(decimal? limit) =>
            limit is null || limit is >= 1 and <= int.MaxValue && limit == decimal.Truncate(limit.Value);

        if (!IsValid(quota))
            errors[quotaKey] = "Số suất phải từ 1 trở lên, hoặc để trống nếu không giới hạn.";
        if (!IsValid(customer))
            errors[customerKey] = "Mỗi khách tối đa phải là số nguyên từ 1 trở lên, hoặc để trống nếu không giới hạn.";
        else if (IsValid(quota) && customer > quota)
            errors[customerKey] = $"Mỗi khách tối đa ({customer:0}) không được lớn hơn số suất ({quota:0}).";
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
                errors[$"variant.{item.VariantId}.salePrice"] = "Giá sau giảm phải thấp hơn giá gốc.";
        }
        if (previous is not null)
        {
            var recorded = await db.OrderItems.AsNoTracking().Where(line => line.PromotionId == previous.PromotionId)
                .Select(line => line.VariantId).Distinct().ToListAsync(ct);
            if (recorded.Count > 0 && previous.Kind != candidate.Kind)
                errors["kind"] = "Chương trình đã có đơn hàng. Không thể đổi loại chương trình.";
            if (recorded.Count > 0 && previous.Scope != candidate.Scope)
                errors["scope"] = "Chương trình đã có đơn hàng. Không thể đổi phạm vi.";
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
                    errors[$"variant.{item.VariantId}.quantityLimit"] = "Số suất phải bằng hoặc lớn hơn số đã bán.";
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

    private static string Status(Promotion campaign, DateTime now) => campaign.EndsAt <= now ? "ended" :
        !campaign.IsActive ? "disabled" : campaign.StartsAt > now ? "upcoming" : "running";

    private static long? TotalQuota(Promotion campaign, int offers)
    {
        if (campaign.Kind != PromotionKinds.Flash)
            return null;
        if (campaign.Scope == PromotionScopes.AllProducts)
            return (long?)campaign.AllProductsQuantityLimit * offers;
        if (campaign.Items.Any(item => item.QuantityLimit is null))
            return null;
        return campaign.Items.Sum(item => (long)item.QuantityLimit!.Value);
    }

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
