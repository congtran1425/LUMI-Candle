namespace LUMI_Candle.Models.Database.Blog;

public sealed class BlogCategory
{
    public static readonly IReadOnlyList<string> Colors = ["rose", "sand", "stone", "sage", "lilac", "sky"];

    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Description { get; set; }
    public string ColorKey { get; set; } = "sand";
    public string? CoverImagePath { get; set; }
    public int SortOrder { get; set; }
    public bool IsVisible { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum BlogArticleState : byte { Draft, Published, Trashed }

public sealed class BlogArticleProduct
{
    public int ArticleId { get; set; }
    public int ProductId { get; set; }
    public int SortOrder { get; set; }
    public bool IsMentioned { get; set; }
    public RelaxArticleEntry Article { get; set; } = null!;
    public Product Product { get; set; } = null!;
}

public sealed class BlogArticleSlugAlias
{
    public string Slug { get; set; } = "";
    public int ArticleId { get; set; }
}

// Public reads are counted separately so they never invalidate the editor's RowVersion.
public sealed class BlogArticleView
{
    public int ArticleId { get; set; }
    public DateOnly Day { get; set; }
    public long Count { get; set; }
}
