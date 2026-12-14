namespace LUMI_Candle.Models.Database;

public sealed class ProductReviewVote
{
    public int ProductReviewId { get; set; }
    public string CustomerUserId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
