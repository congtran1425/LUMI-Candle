using System.Globalization;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services.Catalog;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record NewVariant(string Name, decimal Price, int Stock, bool IsActive = true,
    string? ImagePath = null, bool IsCover = false, int? WeightGrams = null, string? WickType = null);

public sealed record NewProduct(
    int CategoryId,
    int ScentGroupId,
    string SKU,
    string Name,
    string? Description,
    string? TopNotes,
    string? HeartNotes,
    string? BaseNotes,
    string? ImagePath,
    IReadOnlyCollection<NewVariant> Variants,
    bool IsActive = true);

public interface ICatalogService
{
    Task<Product> CreateProductAsync(NewProduct request, CancellationToken cancellationToken = default);
    Task<AdminCatalog> GetAdminCatalogAsync(CancellationToken cancellationToken = default, int? productId = null);
    Task<AdminCatalogProduct> CreateAdminProductAsync(SaveAdminProductRequest request, CancellationToken cancellationToken = default);
    Task<AdminCatalogProduct> UpdateAdminProductAsync(int id, SaveAdminProductRequest request, CancellationToken cancellationToken = default);
    Task<AdminCatalogProduct> StopSellingAsync(int id, DateTime? updatedAt, CancellationToken cancellationToken = default);
}

public sealed class CatalogService(ApplicationDbContext db, ProductImageLibrary images) : ICatalogService
{
    public async Task<Product> CreateProductAsync(NewProduct request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateProductName(request.SKU, request.Name);
        if (request.TopNotes?.Length > 200 || request.HeartNotes?.Length > 200 ||
            request.BaseNotes?.Length > 200 || request.ImagePath?.Length > 512)
            throw new ArgumentException("One or more optional product fields exceed their database length.", nameof(request));
        if (request.Variants is null || request.Variants.Count == 0)
            throw new ArgumentException("Sản phẩm mới cần ít nhất một biến thể.", nameof(request));
        if (request.Variants.Any(x => x is null || !ValidVariant(x.Name, x.Price, x.Stock)))
            throw new ArgumentException("Mỗi biến thể cần tên, giá VND và tồn kho hợp lệ.", nameof(request));
        ValidateUniqueNames(request.Variants.Select(x => x.Name.Trim()));
        if (request.Variants.Any(x => !ValidFilterAttributes(x.WeightGrams, x.WickType)))
            throw new ArgumentException("Khối lượng phải từ 1 đến 5.000g và loại bấc phải hợp lệ.");

        var now = NextUpdate(null);
        var product = new Product
        {
            CategoryId = request.CategoryId,
            ScentGroupId = request.ScentGroupId,
            SKU = request.SKU.Trim(),
            Name = request.Name.Trim(),
            Description = request.Description,
            TopNotes = request.TopNotes,
            HeartNotes = request.HeartNotes,
            BaseNotes = request.BaseNotes,
            ImagePath = request.ImagePath,
            IsActive = request.IsActive,
            CreatedAt = now,
            Variants = request.Variants.Select(x => new ProductVariant
            {
                Name = x.Name.Trim(),
                Price = x.Price,
                Stock = x.Stock,
                WeightGrams = x.WeightGrams,
                WickType = x.WickType,
                ImagePath = x.ImagePath ?? request.ImagePath,
                IsCover = x.IsCover,
                IsActive = x.IsActive,
                CreatedAt = now
            }).ToList()
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CatalogTaxonomyService.LockAsync(db, false, cancellationToken);
        await ValidateAssignmentAsync(request.CategoryId, request.ScentGroupId, null, null, cancellationToken);
        await images.LockForSaveAsync(cancellationToken);
        if (product.Variants.Count(v => v.IsCover) > 1)
            throw new ArgumentException("Mỗi sản phẩm chỉ có một ảnh đại diện.");
        ApplyImages(product, product.Variants.FirstOrDefault(v => v.IsCover));
        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return product;
    }

    public async Task<AdminCatalog> GetAdminCatalogAsync(CancellationToken cancellationToken = default, int? productId = null)
    {
        var categories = await db.Categories.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new AdminCatalogOption(x.CategoryId, x.Name, x.IsActive)).ToListAsync(cancellationToken);
        var scentGroups = await db.ScentGroups.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new AdminCatalogOption(x.ScentGroupId, x.Name, x.IsActive)).ToListAsync(cancellationToken);
        var query = db.Products.AsNoTracking();
        if (productId.HasValue)
            query = query.Where(x => x.ProductId == productId.Value);
        var products = await query.Include(x => x.Variants)
            .OrderBy(x => x.ProductId).ToListAsync(cancellationToken);
        return new AdminCatalog(categories, scentGroups, products.Select(ToAdminProduct).ToArray());
    }

    public async Task<AdminCatalogProduct> CreateAdminProductAsync(
        SaveAdminProductRequest request, CancellationToken cancellationToken = default)
    {
        ValidateAdminVariants(request.Variants);
        if (request.Variants.Any(x => x.Id.HasValue))
            throw new ArgumentException("Sản phẩm mới chỉ nhận biến thể mới.");

        var product = await SaveWithImageAsync(request, path =>
            CreateProductAsync(new NewProduct(request.CategoryId, request.ScentGroupId,
                request.Sku, request.Name, request.Description, request.Notes?.Top, request.Notes?.Heart, request.Notes?.Base, path,
                request.Variants.Select(x => new NewVariant(x.Name, x.Price!.Value, x.Stock!.Value, x.IsActive,
                    x.ImagePath, x.IsCover, x.WeightGrams, x.WickType)).ToArray(),
                request.IsActive), cancellationToken), cancellationToken);
        return ToAdminProduct(product);
    }

    public async Task<AdminCatalogProduct> UpdateAdminProductAsync(
        int id, SaveAdminProductRequest request, CancellationToken cancellationToken = default)
    {
        ValidateAdminVariants(request.Variants);
        var product = await LoadProductAsync(id, cancellationToken);
        EnsureProductVersion(product, request.UpdatedAt);
        ValidateProductName(request.Sku, request.Name);

        var variants = product.Variants.ToDictionary(x => x.VariantId);
        var updates = request.Variants.Where(x => x.Id.HasValue).ToArray();
        var updatedIds = updates.Select(x => x.Id!.Value).ToHashSet();
        if (updatedIds.Count != updates.Length || updatedIds.Any(id => !variants.ContainsKey(id)))
            throw new ArgumentException("Mã biến thể phải thuộc sản phẩm này và chỉ xuất hiện một lần.");

        ValidateUniqueNames(variants.Values.Where(x => !updatedIds.Contains(x.VariantId)).Select(x => x.Name)
            .Concat(request.Variants.Select(x => x.Name.Trim())));

        foreach (var update in updates)
        {
            var variant = variants[update.Id!.Value];
            if (!variant.RowVersion.SequenceEqual(update.RowVersion!))
                throw new DbUpdateConcurrencyException("Biến thể vừa thay đổi giá, tồn kho hoặc trạng thái.");
        }

        var stockUpdates = updates.Where(x => x.Stock.HasValue).ToArray();
        if (stockUpdates.Length > 0)
        {
            var stockIds = stockUpdates.Select(x => x.Id!.Value).ToArray();
            var reserved = await db.OrderItems.Where(x => stockIds.Contains(x.VariantId) &&
                    (x.Order.Status == OrderStatuses.Pending || x.Order.Status == OrderStatuses.Processing))
                .GroupBy(x => x.VariantId)
                .Select(group => new { VariantId = group.Key, Quantity = group.Sum(x => (long)x.Quantity) })
                .ToDictionaryAsync(x => x.VariantId, x => x.Quantity, cancellationToken);
            if (stockUpdates.Any(x => x.Stock!.Value + reserved.GetValueOrDefault(x.Id!.Value) > int.MaxValue))
                throw new ArgumentException("Số tồn vượt giới hạn khi tính phần hàng có thể được hoàn.");
        }

        var oldCategoryId = product.CategoryId;
        var oldScentGroupId = product.ScentGroupId;
        var now = NextUpdate(product.UpdatedAt);
        product.SKU = request.Sku.Trim();
        product.Name = request.Name.Trim();
        product.CategoryId = request.CategoryId;
        product.ScentGroupId = request.ScentGroupId;
        product.Description = request.Description;
        if (request.Notes is { } notes)
        {
            product.TopNotes = notes.Top;
            product.HeartNotes = notes.Heart;
            product.BaseNotes = notes.Base;
        }
        product.IsActive = request.IsActive;
        product.UpdatedAt = now;

        ProductVariant? requestedCover = null;
        foreach (var edit in request.Variants)
        {
            var variant = edit.Id is int variantId ? variants[variantId] : new ProductVariant { CreatedAt = now };
            variant.Name = edit.Name.Trim();
            variant.Price = edit.Price!.Value;
            variant.Stock = edit.Stock ?? variant.Stock;
            if (edit.WeightGramsSpecified) variant.WeightGrams = edit.WeightGrams;
            if (edit.WickTypeSpecified) variant.WickType = edit.WickType;
            variant.IsActive = edit.IsActive;
            variant.ImagePath = edit.RemoveImage ? null : edit.ImagePath ?? variant.ImagePath;
            if (edit.IsCover) requestedCover = variant;
            if (edit.Id.HasValue)
                variant.UpdatedAt = now;
            else
                product.Variants.Add(variant);
        }

        await SaveWithImageAsync(request, async upload =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await CatalogTaxonomyService.LockAsync(db, false, cancellationToken);
            await ValidateAssignmentAsync(request.CategoryId, request.ScentGroupId, oldCategoryId, oldScentGroupId, cancellationToken);
            await images.LockForSaveAsync(cancellationToken);
            // The legacy multipart form changes the cover variant, never all of its siblings.
            if (upload is not null || request.RemoveImage)
            {
                requestedCover ??= product.Variants.FirstOrDefault(v => v.IsCover)
                    ?? product.Variants.FirstOrDefault(v => v.IsActive) ?? product.Variants.First();
                requestedCover.ImagePath = upload;
                if (request.RemoveImage) requestedCover = null;
            }
            ApplyImages(product, requestedCover);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return product;
        }, cancellationToken);
        return ToAdminProduct(product);
    }

    private void ApplyImages(Product product, ProductVariant? requestedCover)
    {
        foreach (var variant in product.Variants)
        {
            if (variant.ImagePath is not null)
                variant.ImagePath = images.Resolve(variant.ImagePath)
                    ?? throw new ArgumentException($"Ảnh của “{variant.Name}” không có trong thư viện sản phẩm.");
            if (variant.IsActive && variant.ImagePath is null)
                throw new ArgumentException($"Hãy chọn ảnh cho biến thể đang bán “{variant.Name}”.");
        }

        var hasActive = product.Variants.Any(v => v.IsActive);
        var choices = product.Variants.Where(v => v.ImagePath is not null && (!hasActive || v.IsActive)).ToList();
        if (requestedCover is not null && !choices.Contains(requestedCover))
            throw new ArgumentException("Hãy chọn ảnh đại diện từ một biến thể đang bán.");

        var cover = requestedCover ?? choices.FirstOrDefault(v => v.IsCover)
            ?? choices.OrderBy(v => v.Price).ThenBy(v => v.VariantId).FirstOrDefault();
        foreach (var variant in product.Variants) variant.IsCover = variant == cover;
        product.ImagePath = cover?.ImagePath;
    }

    private async Task<Product> SaveWithImageAsync(SaveAdminProductRequest request,
        Func<string?, Task<Product>> save, CancellationToken cancellationToken)
    {
        if (request.Image is null) return await save(null);
        var uploaded = await images.SaveAsync(request.Image, cancellationToken);
        try
        {
            return await save(uploaded);
        }
        catch
        {
            await images.DiscardUnusedAsync(uploaded);
            throw;
        }
    }

    public async Task<AdminCatalogProduct> StopSellingAsync(
        int id, DateTime? updatedAt, CancellationToken cancellationToken = default)
    {
        var product = await LoadProductAsync(id, cancellationToken);
        if (product.IsActive)
        {
            EnsureProductVersion(product, updatedAt);
            product.IsActive = false;
            product.UpdatedAt = NextUpdate(product.UpdatedAt);
            await db.SaveChangesAsync(cancellationToken);
        }
        return ToAdminProduct(product);
    }

    private async Task<Product> LoadProductAsync(int id, CancellationToken cancellationToken) =>
        await db.Products.Include(x => x.Variants).SingleOrDefaultAsync(x => x.ProductId == id, cancellationToken)
        ?? throw new KeyNotFoundException("Không tìm thấy sản phẩm.");

    private static void ValidateProductName(string sku, string name)
    {
        if (string.IsNullOrWhiteSpace(sku) || sku.Trim().Length > 50 ||
            string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150)
            throw new ArgumentException("Vui lòng nhập mã SKU và tên sản phẩm hợp lệ.");
    }

    private async Task ValidateAssignmentAsync(int categoryId, int scentGroupId, int? oldCategoryId, int? oldScentGroupId,
        CancellationToken cancellationToken)
    {
        if (categoryId <= 0 || scentGroupId <= 0 ||
            !await db.Categories.AnyAsync(x => x.CategoryId == categoryId && (x.IsActive || x.CategoryId == oldCategoryId), cancellationToken) ||
            !await db.ScentGroups.AnyAsync(x => x.ScentGroupId == scentGroupId && (x.IsActive || x.ScentGroupId == oldScentGroupId), cancellationToken))
            throw new ArgumentException("Vui lòng chọn danh mục và nhóm hương đang hiện hoặc giữ nguyên mục đã gán.");
    }

    private static bool ValidVariant(string name, decimal? price, int? stock) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 100 &&
        price is decimal amount && DatabaseMoney.IsWholeVnd(amount) && stock is not < 0;

    private static bool ValidFilterAttributes(int? weightGrams, string? wickType) =>
        (weightGrams is null or >= 1 and <= 5000) && (wickType is null or "cotton" or "wood");

    private static void ValidateAdminVariants(IReadOnlyList<SaveAdminVariantRequest> variants)
    {
        if (variants is null || variants.Any(x => x is null || !ValidVariant(x.Name, x.Price, x.Stock) ||
                (x.Id.HasValue ? x.RowVersion?.Length != 8 : !x.Stock.HasValue)))
            throw new ArgumentException("Kiểm tra tên, giá và tồn kho. Mỗi biến thể đang sửa cần phiên bản đã tải.");
        if (variants.Any(x => !ValidFilterAttributes(x.WeightGrams, x.WickType)))
            throw new ArgumentException("Khối lượng phải từ 1 đến 5.000g và loại bấc phải hợp lệ.");
        if (variants.Count(v => v.IsCover) > 1 || variants.Any(v => v.RemoveImage && (v.ImagePath is not null || v.IsCover)))
            throw new ArgumentException("Hãy chọn đúng một ảnh đại diện và kiểm tra các ảnh vừa gỡ.");
    }

    private static void ValidateUniqueNames(IEnumerable<string> names)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (names.Any(name => !used.Add(name)))
            throw new ArgumentException("Tên biến thể phải khác nhau trong cùng sản phẩm.");
    }

    private static void EnsureProductVersion(Product product, DateTime? updatedAt)
    {
        if (product.UpdatedAt != updatedAt)
            throw new DbUpdateConcurrencyException("Sản phẩm vừa được cập nhật.");
    }

    private static DateTime NextUpdate(DateTime? previous)
    {
        // Use the same timestamp precision in the API response and PostgreSQL.
        const int ticksPerMicrosecond = 10;
        var ticks = DateTime.UtcNow.Ticks;
        var now = new DateTime(ticks - ticks % ticksPerMicrosecond, DateTimeKind.Utc);
        return previous >= now ? previous.Value.AddTicks(ticksPerMicrosecond) : now;
    }

    private AdminCatalogProduct ToAdminProduct(Product product) =>
        new(product.ProductId, product.SKU, product.Name, product.CategoryId, product.ScentGroupId,
            product.Description, product.IsActive, product.UpdatedAt,
            product.Variants.OrderBy(x => x.VariantId).Select(x => new AdminCatalogVariant(x.VariantId,
                x.Name, x.Price.ToString("0", CultureInfo.InvariantCulture), x.Stock, x.IsActive, x.RowVersion,
                images.ResolveVariant(product.SKU, x), x.IsCover, x.WeightGrams, x.WickType)).ToArray(),
            images.ResolveCover(product),
            new ProductNotes { Top = product.TopNotes, Heart = product.HeartNotes, Base = product.BaseNotes });
}
