using LUMI_Candle.Models.Identity;

namespace LUMI_Candle.Models.Database;

public sealed class WishlistItem
{
    public int WishlistItemId { get; set; }
    public string CustomerUserId { get; set; } = string.Empty;
    public int ProductId { get; set; }
    public DateTime CreatedAt { get; set; }
    public CustomerUser CustomerUser { get; set; } = null!;
    public Product Product { get; set; } = null!;
}
