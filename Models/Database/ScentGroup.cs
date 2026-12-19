namespace LUMI_Candle.Models.Database;

public sealed class ScentGroup : ICatalogTaxonomyItem
{
    public int ScentGroupId { get; set; }
    int ICatalogTaxonomyItem.Id => ScentGroupId;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public string? ColorHex { get; set; }
    public int SortOrder { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<Product> Products { get; set; } = new List<Product>();
}
