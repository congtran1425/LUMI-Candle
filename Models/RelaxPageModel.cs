using LUMI_Candle.Services.Blog;

namespace LUMI_Candle.Models;

public sealed class RelaxPageModel
{
    public IReadOnlyList<RelaxSound> Sounds { get; init; } = [];
    public IReadOnlyList<RelaxArticle> Articles { get; init; } = [];

    public IReadOnlyList<RelaxArticleCategory> Categories { get; init; } = [];
    public RelaxArticle? FeaturedArticle { get; init; }
    public string? SelectedCategory { get; init; }
    public int TotalArticles { get; init; }
    public int ArticlePage { get; init; }
    public int ArticlePageCount { get; init; }

    public static RelaxPageModel Create(IReadOnlyList<RelaxArticle> articles, string? category = null, int page = 1,
        IReadOnlyDictionary<string, int>? counts = null)
    {
        const int pageSize = 9;
        var groups = articles.GroupBy(article => article.FilterSlug, StringComparer.Ordinal)
            .OrderBy(group => group.First().CategoryOrder)
            .Select(group =>
            {
                var groupArticles = group.ToArray();
                return new RelaxArticleCategory(group.Key, groupArticles[0].Category, groupArticles[0].CategoryColor,
                    groupArticles, counts?.GetValueOrDefault(group.Key) ?? groupArticles.Length);
            })
            .ToArray();
        var current = groups.FirstOrDefault(group => group.Slug == category);
        var pageCount = current is null ? 1 : Math.Max(1, (current.Articles.Count + pageSize - 1) / pageSize);
        page = Math.Clamp(page, 1, pageCount);
        return new RelaxPageModel
        {
        Sounds =
        [
            new("rain", "Tiếng mưa",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M7 15a4 4 0 0 1 .5-8A5.5 5.5 0 0 1 18 8a3.5 3.5 0 0 1 0 7z\"/><path d=\"M8 18l-1 2M12 18l-1 2M16 18l-1 2\"/></svg>",
                "~/media/audio/rain.mp3", "~/media/video/rain.mp4", "Đang phát: Mưa đêm bên hiên nhà"),
            new("fire", "Lửa tí tách",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M12 3c1 3 5 5 5 10a5 5 0 0 1-10 0c0-2 1-3.5 2-4.5 0 2 1 3 2 3 0-3-1-5 1-8.5z\"/></svg>",
                "~/media/audio/fire.mp3", "~/media/video/fire.mp4", "Đang phát: Lửa củi tí tách"),
            new("music", "Nhạc nhẹ",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M9 18V5l11-2v13\"/><circle cx=\"6\" cy=\"18\" r=\"3\"/><circle cx=\"17\" cy=\"16\" r=\"3\"/></svg>",
                "~/media/audio/music.mp3", "~/media/video/music.mp4", "Đang phát: Nhạc nhẹ buổi tối"),
            new("none", "Yên lặng",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M11 5 6 9H3v6h3l5 4z\"/><path d=\"m22 9-6 6M16 9l6 6\"/></svg>",
                null, null, "Yên lặng, chỉ có ánh nến")
        ],
            Articles = current is null ? articles : current.Articles.Skip((page - 1) * pageSize).Take(pageSize).ToArray(),
            Categories = groups,
            FeaturedArticle = current is null ? articles.FirstOrDefault() : null,
            SelectedCategory = current?.Slug,
            TotalArticles = articles.Count,
            ArticlePage = page,
            ArticlePageCount = pageCount
        };
    }
}

public sealed record RelaxSound(
    string Key,
    string Label,
    string IconSvg,
    string? AudioUrl,
    string? VideoUrl,
    string NowPlayingText);

public sealed record RelaxArticle(
    string Title,
    string Slug,
    string Category,
    string Excerpt,
    string ImageUrl,
    int ReadMinutes,
    bool IsFeatured,
    int CategoryOrder = 0,
    string CategoryColor = "sand",
    string? CategorySlug = null,
    string Author = "Đội ngũ Lumi")
{
    public string FilterSlug => CategorySlug ?? BlogSlug.FromTitle(Category, 100);
}

public sealed record RelaxArticleCategory(string Slug, string Name, string Color, IReadOnlyList<RelaxArticle> Articles, int PublishedCount);
