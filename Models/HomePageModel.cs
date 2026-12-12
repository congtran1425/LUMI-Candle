namespace LUMI_Candle.Models;

public sealed record HomePageModel(IReadOnlyList<CustomerProduct> FeaturedProducts, bool CanSubscribe);
