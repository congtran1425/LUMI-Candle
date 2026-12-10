namespace LUMI_Candle.Models.Database;

public sealed class Product
{
    public int ProductId { get; set; }
    public int CategoryId { get; set; }
    public int ScentGroupId { get; set; }
    public string SKU { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? TopNotes { get; set; }
    public string? HeartNotes { get; set; }
    public string? BaseNotes { get; set; }
    public string? ImagePath { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Category Category { get; set; } = null!;
    public ScentGroup ScentGroup { get; set; } = null!;
    public ICollection<ProductVariant> Variants { get; set; } = new List<ProductVariant>();
}
