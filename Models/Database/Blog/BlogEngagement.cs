namespace LUMI_Candle.Models.Database.Blog;

public enum BlogCommentState : byte { Pending, Approved, Hidden, Spam }
public enum BlogReactionType : byte { Love, Warm, Helpful, Calm }

public sealed class BlogComment
{
    public int Id { get; set; }
    public int ArticleId { get; set; }
    public RelaxArticleEntry Article { get; set; } = null!;
    public int? ParentCommentId { get; set; }
    public BlogComment? ParentComment { get; set; }
    public string? UserId { get; set; }
    public string AuthorName { get; set; } = "";
    public string Content { get; set; } = "";
    public BlogCommentState Status { get; set; }
    public bool IsAuthorReply { get; set; }
    public string? SpamReason { get; set; }
    public bool IsVerifiedBuyer { get; set; }
    public int LikeCount { get; set; }
    public string? IpHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ModeratedAt { get; set; }
    public string? ModeratedByUserId { get; set; }
}

public sealed class BlogReaction
{
    public int Id { get; set; }
    public int ArticleId { get; set; }
    public BlogReactionType ReactionType { get; set; }
    public string? UserId { get; set; }
    public string VisitorKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class BlogCommentLike
{
    public int CommentId { get; set; }
    public string VisitorKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class BlogSettings
{
    public int Id { get; set; } = 1;
    public bool RequireApproval { get; set; } = true;
    public bool AutoApproveBuyers { get; set; } = true;
    public bool HoldCommentsWithLinks { get; set; } = true;
    public bool AllowGuestComments { get; set; }
    public string BlockedKeywords { get; set; } = "";
}

public sealed class BlogBlockedUser
{
    public string UserId { get; set; } = "";
    public DateTimeOffset BlockedAt { get; set; }
    public string? BlockedByUserId { get; set; }
}
