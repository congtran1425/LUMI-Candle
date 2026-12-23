using LUMI_Candle.Services.Promotions;

namespace LUMI_Candle.Models;

public sealed record HomePageModel(IReadOnlyList<CustomerProduct> FeaturedProducts)
{
    public IReadOnlyList<PromotionDisplayCampaign> Campaigns { get; init; } = [];
    public IReadOnlyList<HomeBestSeller> BestSellers { get; init; } = [];
}

public sealed record HomeBestSeller(CustomerProduct Product, long SoldQuantity);
