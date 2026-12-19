using LUMI_Candle.Services.Promotions;

namespace LUMI_Candle.Models;

public sealed record HomePageModel(IReadOnlyList<CustomerProduct> FeaturedProducts, bool CanSubscribe)
{
    public IReadOnlyList<PromotionDisplayCampaign> Campaigns { get; init; } = [];
}
