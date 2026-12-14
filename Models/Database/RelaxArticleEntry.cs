using LUMI_Candle.Models.Database.Blog;

namespace LUMI_Candle.Models.Database;

public sealed class RelaxArticleEntry
{
    public const int TitleLimit = 200;
    public const int SlugLimit = 220;
    public const int CategoryLimit = 100;
    public const int ExcerptLimit = 400;
    public const int CoverLimit = 512;

    public int Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Excerpt { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string CoverPath { get; set; } = string.Empty;
    public int ReadMinutes { get; set; }
    public bool IsFeatured { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public int? BlogCategoryId { get; set; }
    public BlogCategory? BlogCategory { get; set; }
    public string ContentJson { get; set; } = "[]";
    public string HeadingsJson { get; set; } = "[]";
    public int WordCount { get; set; }
    public string? CoverAlt { get; set; }
    public string? WorkingDraftJson { get; set; }
    public bool ShowToc { get; set; } = true;
    public BlogArticleState Status { get; set; }
    public DateTimeOffset? TrashedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public bool AllowComments { get; set; } = true;
    public string AuthorName { get; set; } = "Đội ngũ Lumi";
    public string? AuthorUserId { get; set; }
    public string? SeoTitle { get; set; }
    public string? SeoDescription { get; set; }
    public ICollection<BlogArticleProduct> RelatedProducts { get; set; } = [];

}
