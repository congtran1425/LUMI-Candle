namespace LUMI_Candle.Models.Database;

public sealed class ProductReview
{
    public int ProductReviewId { get; set; }
    public int ProductId { get; set; }
    public int OrderItemId { get; set; }
    public string CustomerUserId { get; set; } = string.Empty;
    public string ReviewerName { get; set; } = string.Empty;
    public string VariantNameSnapshot { get; set; } = string.Empty;
    public byte Rating { get; set; }
    public string Comment { get; set; } = string.Empty;
    public string? ImagePaths { get; set; }
    public int HelpfulCount { get; set; }
    public string? AdminReply { get; set; }
    public DateTime? AdminRepliedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public OrderItem OrderItem { get; set; } = null!;
    public ICollection<ProductReviewVote> Votes { get; set; } = new List<ProductReviewVote>();
}
