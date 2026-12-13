namespace LUMI_Candle.Models;

public sealed class RelaxPageModel
{
    public IReadOnlyList<RelaxSound> Sounds { get; init; } = [];
    public IReadOnlyList<RelaxArticle> Articles { get; init; } = [];

    public static RelaxPageModel Create(IReadOnlyList<RelaxArticle> articles) => new()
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
        Articles = articles
    };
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
    string CategoryColor = "sand");
