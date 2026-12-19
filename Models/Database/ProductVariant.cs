namespace LUMI_Candle.Models.Database;

public sealed class ProductVariant
{
    public int VariantId { get; set; }
    public int ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ImagePath { get; set; }
    public bool IsCover { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public int? WeightGrams { get; set; }
    public string? WickType { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = null!;
    public Product Product { get; set; } = null!;
    public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();
}
