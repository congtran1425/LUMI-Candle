namespace LUMI_Candle.Models;

public sealed record VariantPhoto(string Name, string? ImagePath, bool Selected);
public sealed record ProductGallery(string Name, string CoverPath, IReadOnlyList<VariantPhoto> Photos);
