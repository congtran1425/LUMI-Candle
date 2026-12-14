namespace LUMI_Candle.Services;

public sealed record ProductReviewStats(int Count, decimal Average, IReadOnlyDictionary<int, int> ByRating,
    int WithImages, int Unanswered, long Sold);

public sealed record ProductReviewPurchase(int OrderItemId, string OrderCode, string VariantName);

public sealed record ProductReviewEntry(int Id, string ReviewerName, string VariantName, byte Rating,
    string Comment, IReadOnlyList<string> ImagePaths, int HelpfulCount, bool LikedByUser, bool IsOwn,
    string? AdminReply, DateTime? AdminRepliedAt, DateTime CreatedAt, string? OrderCode);

public sealed record ProductReviewPage(ProductReviewStats Stats, IReadOnlyList<ProductReviewEntry> Reviews,
    int Page, int PageCount, int TotalCount, IReadOnlyList<ProductReviewPurchase> EligibleItems, bool HasCompletedPurchase);

public sealed class ProductReviewException(string message) : InvalidOperationException(message);
