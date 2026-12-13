namespace LUMI_Candle.Models.Database;

public sealed class RelaxArticleEntry
{
    public const int TitleLimit = 150;
    public const int SlugLimit = 120;
    public const int CategoryLimit = 60;
    public const int ExcerptLimit = 350;
    public const int BodyLimit = 24000;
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
}
