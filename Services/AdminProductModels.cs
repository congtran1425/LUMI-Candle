using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace LUMI_Candle.Services;

public sealed record AdminCatalogOption(int Id, string Name, bool IsActive = true);

public sealed record AdminCatalogVariant(int Id, string Name, string Price, int Stock, bool IsActive,
    byte[] RowVersion, string? ImagePath, bool IsCover, int? WeightGrams = null, string? WickType = null);

public sealed record AdminCatalogProduct(int Id, string Sku, string Name, int CategoryId, int ScentGroupId,
    string? Description, bool IsActive, DateTime? UpdatedAt, IReadOnlyList<AdminCatalogVariant> Variants,
    string? ImagePath, ProductNotes Notes);

public sealed record AdminCatalog(IReadOnlyList<AdminCatalogOption> Categories,
    IReadOnlyList<AdminCatalogOption> ScentGroups, IReadOnlyList<AdminCatalogProduct> Products);

public sealed class ProductNotes
{
    [StringLength(200)]
    public string? Top { get; init; }
    [StringLength(200)]
    public string? Heart { get; init; }
    [StringLength(200)]
    public string? Base { get; init; }
}

public sealed class SaveAdminProductRequest
{
    [Required, StringLength(50)]
    public string Sku { get; init; } = string.Empty;

    [Required, StringLength(150)]
    public string Name { get; init; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int CategoryId { get; init; }

    [Range(1, int.MaxValue)]
    public int ScentGroupId { get; init; }

    public string? Description { get; init; }
    public ProductNotes? Notes { get; init; }
    public bool IsActive { get; init; } = true;
    public DateTime? UpdatedAt { get; init; }

    [JsonIgnore]
    public IFormFile? Image { get; init; }
    public bool RemoveImage { get; init; }

    [Required]
    public List<SaveAdminVariantRequest> Variants { get; init; } = [];
}

public sealed class SaveAdminVariantRequest
{
    [Range(1, int.MaxValue)]
    public int? Id { get; init; }

    [Required, StringLength(100)]
    public string Name { get; init; } = string.Empty;

    [Required, JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public decimal? Price { get; init; }

    [Range(0, int.MaxValue)]
    public int? Stock { get; init; }

    private int? weightGrams;
    private string? wickType;

    [Range(1, 5000)]
    public int? WeightGrams
    {
        get => weightGrams;
        init { weightGrams = value; WeightGramsSpecified = true; }
    }

    [StringLength(16)]
    [RegularExpression("cotton|wood")]
    public string? WickType
    {
        get => wickType;
        init { wickType = value; WickTypeSpecified = true; }
    }

    // An older admin client omitting a field must not erase its persisted value.
    [JsonIgnore]
    public bool WeightGramsSpecified { get; private set; }

    [JsonIgnore]
    public bool WickTypeSpecified { get; private set; }

    public bool IsActive { get; init; } = true;
    public byte[]? RowVersion { get; init; }
    [StringLength(512)]
    public string? ImagePath { get; init; }
    public bool RemoveImage { get; init; }
    public bool IsCover { get; init; }
}

public sealed record StopAdminProductRequest(DateTime? UpdatedAt);
