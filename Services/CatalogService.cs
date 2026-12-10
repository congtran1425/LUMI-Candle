using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record NewVariant(string Name, decimal Price, int Stock);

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
    IReadOnlyCollection<NewVariant> Variants);

public interface ICatalogService
{
    Task<Product> CreateProductAsync(NewProduct request, CancellationToken cancellationToken = default);
}

public sealed class CatalogService(ApplicationDbContext db) : ICatalogService
{
    public async Task<Product> CreateProductAsync(NewProduct request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CategoryId <= 0 || request.ScentGroupId <= 0)
            throw new ArgumentException("A valid category and scent group are required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.SKU) || request.SKU.Trim().Length > 50)
            throw new ArgumentException("SKU is required and must be at most 50 characters.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150)
            throw new ArgumentException("Product name is required and must be at most 150 characters.", nameof(request));
        if (request.TopNotes?.Length > 200 || request.HeartNotes?.Length > 200 ||
            request.BaseNotes?.Length > 200 || request.ImagePath?.Length > 512)
            throw new ArgumentException("One or more optional product fields exceed their database length.", nameof(request));
        if (request.Variants is null || request.Variants.Count == 0)
            throw new ArgumentException("A product must be created with at least one variant.", nameof(request));
        if (request.Variants.Any(x => string.IsNullOrWhiteSpace(x.Name) || x.Name.Trim().Length > 100 || x.Price < 0 || decimal.Truncate(x.Price) != x.Price || x.Stock < 0))
            throw new ArgumentException("Variants require a name, a non-negative whole-VND price, and non-negative stock.", nameof(request));
        if (request.Variants.Select(x => x.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.Variants.Count)
            throw new ArgumentException("Variant names must be unique within a product.", nameof(request));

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
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            Variants = request.Variants.Select(x => new ProductVariant
            {
                Name = x.Name.Trim(),
                Price = x.Price,
                Stock = x.Stock,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            }).ToList()
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return product;
    }
}
