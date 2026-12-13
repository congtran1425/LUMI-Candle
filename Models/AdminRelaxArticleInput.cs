using System.ComponentModel.DataAnnotations;
using LUMI_Candle.Models.Database;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace LUMI_Candle.Models;

public sealed class AdminRelaxArticleInput
{
    public static IReadOnlyList<string> Topics { get; } =
        ["Chăm sóc tinh thần", "Mẹo dùng nến", "Câu chuyện Lumi"];

    public static IReadOnlyList<RelaxCoverOption> Covers { get; } =
    [
        new("~/images/lumi/about/candle.jpg", "Rót sáp nến"),
        new("~/images/products/defaults/CANDLE-LAV-001.png", "Nến oải hương"),
        new("~/images/lumi/relax/evening-reading.webp", "Buổi tối bên sách và nến"),
        new("~/images/lumi/about/scents.webp", "Những hũ nến Lumi"),
        new("~/images/lumi/story.jpg", "Góc nhỏ của Lumi")
    ];

    [Display(Name = "Tiêu đề")]
    [Required(ErrorMessage = "Hãy nhập tiêu đề bài viết.")]
    [StringLength(RelaxArticleEntry.TitleLimit, ErrorMessage = "Tiêu đề tối đa {1} ký tự.")]
    public string? Title { get; set; }

    [Display(Name = "Đường dẫn bài")]
    [StringLength(RelaxArticleEntry.SlugLimit, ErrorMessage = "Đường dẫn tối đa {1} ký tự.")]
    public string? Slug { get; set; }

    [Display(Name = "Chủ đề")]
    [StringLength(RelaxArticleEntry.CategoryLimit, ErrorMessage = "Chủ đề tối đa {1} ký tự.")]
    public string? Category { get; set; }

    [Display(Name = "Lời dẫn")]
    [StringLength(RelaxArticleEntry.ExcerptLimit, ErrorMessage = "Lời dẫn tối đa {1} ký tự.")]
    public string? Excerpt { get; set; }

    [Display(Name = "Nội dung")]
    [StringLength(RelaxArticleEntry.BodyLimit, ErrorMessage = "Nội dung tối đa {1} ký tự.")]
    public string? Body { get; set; }

    [Display(Name = "Ảnh bìa")]
    [StringLength(RelaxArticleEntry.CoverLimit, ErrorMessage = "Đường dẫn ảnh bìa quá dài.")]
    public string? CoverPath { get; set; }

    [Display(Name = "Ưu tiên làm bài nổi bật")]
    public bool IsFeatured { get; set; }

    public string? Version { get; set; }

    [BindNever]
    public int? ArticleId { get; set; }

    [BindNever]
    public string? CurrentSlug { get; set; }

    [BindNever]
    public bool IsPublished { get; set; }
}

public sealed record RelaxCoverOption(string Path, string Label);

public sealed record AdminRelaxArticleRow(int Id, string Title, string Slug, string Category, DateTimeOffset? PublishedAt);
