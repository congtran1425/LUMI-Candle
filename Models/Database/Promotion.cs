namespace LUMI_Candle.Models.Database;

public static class PromotionKinds
{
    public const string Normal = "normal";
    public const string Seasonal = "seasonal";
    public const string Flash = "flash";
}

public static class PromotionScopes
{
    public const string AllProducts = "all_products";
    public const string Selected = "selected";
}

public sealed class Promotion
{
    public int PromotionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = PromotionKinds.Normal;
    public string Scope { get; set; } = PromotionScopes.Selected;
    public decimal? AllProductsPercent { get; set; }
    public int? AllProductsQuantityLimit { get; set; }
    public int? AllProductsPerCustomerLimit { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public ICollection<PromotionItem> Items { get; set; } = new List<PromotionItem>();
}

public sealed class PromotionItem
{
    public int PromotionItemId { get; set; }
    public int PromotionId { get; set; }
    public int VariantId { get; set; }
    public decimal SalePrice { get; set; }
    public int? QuantityLimit { get; set; }
    public int? PerCustomerLimit { get; set; }
    public Promotion Promotion { get; set; } = null!;
    public ProductVariant Variant { get; set; } = null!;
}
