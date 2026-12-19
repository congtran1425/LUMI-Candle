namespace LUMI_Candle.Models.Database;

public interface ICatalogTaxonomyItem
{
    int Id { get; }
    string Name { get; set; }
    string? Description { get; set; }
    bool IsActive { get; set; }
    int SortOrder { get; set; }
    DateTime CreatedAt { get; set; }
    DateTime? UpdatedAt { get; set; }
}
