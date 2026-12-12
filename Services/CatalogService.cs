using System.Globalization;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record NewVariant(string Name, decimal Price, int Stock, bool IsActive = true);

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
    Task<AdminCatalog> GetAdminCatalogAsync(CancellationToken cancellationToken = default);
    Task<AdminCatalogProduct> CreateAdminProductAsync(SaveAdminProductRequest request, CancellationToken cancellationToken = default);
    Task<AdminCatalogProduct> UpdateAdminProductAsync(int id, SaveAdminProductRequest request, CancellationToken cancellationToken = default);
    Task<AdminCatalogProduct> StopSellingAsync(int id, DateTime? updatedAt, CancellationToken cancellationToken = default);
}

public sealed class CatalogService(ApplicationDbContext db, ProductImageStore images) : ICatalogService
{
    public async Task<Product> CreateProductAsync(NewProduct request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await ValidateProductAsync(request.CategoryId, request.ScentGroupId, request.SKU, request.Name, cancellationToken);
        if (request.TopNotes?.Length > 200 || request.HeartNotes?.Length > 200 ||
            request.BaseNotes?.Length > 200 || request.ImagePath?.Length > 512)
            throw new ArgumentException("One or more optional product fields exceed their database length.", nameof(request));
        if (request.Variants is null || request.Variants.Count == 0)
            throw new ArgumentException("Sản phẩm mới cần ít nhất một biến thể.", nameof(request));
        if (request.Variants.Any(x => x is null || !ValidVariant(x.Name, x.Price, x.Stock)))
            throw new ArgumentException("Mỗi biến thể cần tên, giá VND và tồn kho hợp lệ.", nameof(request));
        ValidateUniqueNames(request.Variants.Select(x => x.Name.Trim()));

        var now = DateTime.UtcNow;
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
                IsActive = x.IsActive,
                CreatedAt = now
            }).ToList()
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return product;
    }

    public async Task<AdminCatalog> GetAdminCatalogAsync(CancellationToken cancellationToken = default)
    {
        var categories = await db.Categories.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new AdminCatalogOption(x.CategoryId, x.Name)).ToListAsync(cancellationToken);
        var scentGroups = await db.ScentGroups.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new AdminCatalogOption(x.ScentGroupId, x.Name)).ToListAsync(cancellationToken);
        var products = await db.Products.AsNoTracking().Include(x => x.Variants)
            .OrderBy(x => x.ProductId).ToListAsync(cancellationToken);
        return new AdminCatalog(categories, scentGroups, products.Select(ToAdminProduct).ToArray());
    }

    public async Task<AdminCatalogProduct> CreateAdminProductAsync(
        SaveAdminProductRequest request, CancellationToken cancellationToken = default)
    {
        ValidateAdminVariants(request.Variants);
        if (request.Variants.Any(x => x.Id.HasValue))
            throw new ArgumentException("Sản phẩm mới chỉ nhận biến thể mới.");

        var product = await SaveWithImageAsync(request, null, path =>
            CreateProductAsync(new NewProduct(request.CategoryId, request.ScentGroupId,
                request.Sku, request.Name, request.Description, null, null, null, path,
                request.Variants.Select(x => new NewVariant(x.Name, x.Price!.Value, x.Stock!.Value, x.IsActive)).ToArray(),
                request.IsActive), cancellationToken), cancellationToken);
        return ToAdminProduct(product);
    }

    public async Task<AdminCatalogProduct> UpdateAdminProductAsync(
        int id, SaveAdminProductRequest request, CancellationToken cancellationToken = default)
    {
        ValidateAdminVariants(request.Variants);
        var product = await LoadProductAsync(id, cancellationToken);
        EnsureProductVersion(product, request.UpdatedAt);
        await ValidateProductAsync(request.CategoryId, request.ScentGroupId, request.Sku, request.Name, cancellationToken);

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

        var now = NextUpdate(product.UpdatedAt);
        product.SKU = request.Sku.Trim();
        product.Name = request.Name.Trim();
        product.CategoryId = request.CategoryId;
        product.ScentGroupId = request.ScentGroupId;
        product.Description = request.Description;
        product.IsActive = request.IsActive;
        product.UpdatedAt = now;

        foreach (var edit in request.Variants)
        {
            var variant = edit.Id is int variantId ? variants[variantId] : new ProductVariant { CreatedAt = now };
            variant.Name = edit.Name.Trim();
            variant.Price = edit.Price!.Value;
            variant.Stock = edit.Stock ?? variant.Stock;
            variant.IsActive = edit.IsActive;
            if (edit.Id.HasValue)
                variant.UpdatedAt = now;
            else
                product.Variants.Add(variant);
        }

        await SaveWithImageAsync(request, product.ImagePath, async path =>
        {
            product.ImagePath = path;
            await db.SaveChangesAsync(cancellationToken);
            return product;
        }, cancellationToken);
        return ToAdminProduct(product);
    }

    private async Task<Product> SaveWithImageAsync(SaveAdminProductRequest request, string? previous,
        Func<string?, Task<Product>> save, CancellationToken cancellationToken)
    {
        if (request.Image is null && !request.RemoveImage)
            return await save(previous);

        // Keep the existing image available until the product and its variants are committed.
        var removePrevious = ProductImageStore.IsUpload(previous) &&
            await db.Products.CountAsync(p => p.ImagePath == previous, cancellationToken) == 1;
        var uploaded = request.Image is null ? null : await images.SaveAsync(request.Image, cancellationToken);
        Product product;
        try
        {
            product = await save(uploaded);
        }
        catch
        {
            images.DeleteUpload(uploaded);
            throw;
        }

        if (removePrevious) images.DeleteUpload(previous);
        return product;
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

    private async Task ValidateProductAsync(int categoryId, int scentGroupId, string sku, string name,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sku) || sku.Trim().Length > 50 ||
            string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150)
            throw new ArgumentException("Vui lòng nhập mã SKU và tên sản phẩm hợp lệ.");
        if (categoryId <= 0 || scentGroupId <= 0 ||
            !await db.Categories.AnyAsync(x => x.CategoryId == categoryId, cancellationToken) ||
            !await db.ScentGroups.AnyAsync(x => x.ScentGroupId == scentGroupId, cancellationToken))
            throw new ArgumentException("Vui lòng chọn danh mục và nhóm hương hợp lệ.");
    }

    private static bool ValidVariant(string name, decimal? price, int? stock) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 100 &&
        price is decimal amount && DatabaseMoney.IsWholeVnd(amount) && stock is not < 0;

    private static void ValidateAdminVariants(IReadOnlyList<SaveAdminVariantRequest> variants)
    {
        if (variants is null || variants.Any(x => x is null || !ValidVariant(x.Name, x.Price, x.Stock) ||
                (x.Id.HasValue ? x.RowVersion?.Length != 8 : !x.Stock.HasValue)))
            throw new ArgumentException("Kiểm tra tên, giá và tồn kho. Mỗi biến thể đang sửa cần phiên bản đã tải.");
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
        var now = DateTime.UtcNow;
        return previous >= now ? previous.Value.AddTicks(1) : now;
    }

    private AdminCatalogProduct ToAdminProduct(Product product) =>
        new(product.ProductId, product.SKU, product.Name, product.CategoryId, product.ScentGroupId,
            product.Description, product.IsActive, product.UpdatedAt,
            product.Variants.OrderBy(x => x.VariantId).Select(x => new AdminCatalogVariant(x.VariantId,
                x.Name, x.Price.ToString("0", CultureInfo.InvariantCulture), x.Stock, x.IsActive, x.RowVersion)).ToArray(),
            images.Resolve(product.ImagePath));
}
