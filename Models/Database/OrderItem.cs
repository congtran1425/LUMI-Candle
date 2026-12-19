namespace LUMI_Candle.Models.Database;

public sealed class OrderItem
{
    public int OrderItemId { get; set; }
    public int OrderId { get; set; }
    public int VariantId { get; set; }
    public string ProductNameSnapshot { get; set; } = string.Empty;
    public string ProductSKUSnapshot { get; set; } = string.Empty;
    public string VariantNameSnapshot { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public decimal? OriginalUnitPrice { get; set; }
    public int? PromotionId { get; set; }
    public string? PromotionNameSnapshot { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }
    public Order Order { get; set; } = null!;
    public ProductVariant Variant { get; set; } = null!;
}
