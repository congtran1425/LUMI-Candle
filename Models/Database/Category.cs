namespace LUMI_Candle.Models.Database;

public sealed class Category : ICatalogTaxonomyItem
{
    public int CategoryId { get; set; }
    int ICatalogTaxonomyItem.Id => CategoryId;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<Product> Products { get; set; } = new List<Product>();
}
