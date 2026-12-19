using System.Text.Json;
using System.Text.Json.Serialization;
using LUMI_Candle.Models.Database.Blog;

namespace LUMI_Candle.Services.Blog;

public sealed class BlogRequestException(int status, string message, int? block = null) : Exception(message)
{
    public int Status { get; } = status;
    public int? Block { get; } = block;
    public static BlogRequestException Invalid(string message) => new(400, message);
    public static BlogRequestException Missing(string message) => new(404, message);
    public static BlogRequestException Conflict(string message) => new(409, message);
}

public sealed record BlogBlock(string Type, JsonElement Data);
public sealed record BlogHeading(string Id, string Text, int Level);
public sealed record BlogContent(IReadOnlyList<BlogBlock> Blocks, IReadOnlyList<BlogHeading> Headings, int WordCount, string Text)
{
    public int ReadMinutes => Math.Max(1, (int)Math.Ceiling(WordCount / 200d));
}

public sealed record BlogProductInput(int ProductId, bool IsMentioned);
public sealed record BlogProductChoice(int ProductId, string Sku, string Name,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] decimal? Price, int Stock, string? Image, int ScentGroupId, decimal? OriginalPrice = null);

public sealed record BlogReactionCount(int Type, int Count);
public sealed record BlogPublicReactions(IReadOnlyList<BlogReactionCount> Counts, int? Selected);
public sealed record BlogPublicDiscussion(IReadOnlyList<BlogPublicComment> Comments, int CommentTotal,
    int Remaining, BlogPublicReactions Reactions);

public sealed record BlogArticleInput(
    string? Title, string? Slug, string? Excerpt, string? CoverImagePath, int? CategoryId,
    BlogBlock[]? Content, BlogProductInput[]? Products, bool ShowToc = true, bool IsFeatured = false,
    bool AllowComments = true, string? AuthorName = null, string? SeoTitle = null, string? SeoDescription = null,
    string? Status = null, DateTimeOffset? PublishedAt = null, string? RowVersion = null, bool Autosave = false,
    string? CoverAlt = null);

public sealed record BlogCategoryInput(string? Name, string? Slug, string? Description, string? ColorKey,
    string? CoverImagePath, bool IsVisible = true);
public sealed record BlogArticleStatusInput(string Status, DateTimeOffset? PublishedAt, string? RowVersion);
public sealed record BlogQuickEditInput(string? Title, string? Slug, int? CategoryId, string? AuthorName, string? RowVersion);
public sealed record BlogBulkInput(int[]? Ids, string Action, int? CategoryId);
public sealed record BlogCategoryRemoveInput(int? MoveToCategoryId);
public sealed record BlogCategoryOrderInput(int[]? Ids);
public sealed record BlogReplyInput(string? Content);
public sealed record BlogModerationInput(bool BlockUser);
public sealed record BlogSettingsInput(bool RequireApproval, bool AutoApproveBuyers, bool HoldCommentsWithLinks,
    bool AllowGuestComments, string? BlockedKeywords);
public sealed record BlogReactionInput(BlogReactionType? ReactionType);
public sealed record BlogMedia(string Src, int Width, int Height, string? Label = null);

internal static class BlogInput
{
    public static string Text(string? value, int max, string label)
    {
        var trimmed = value?.Trim() ?? "";
        if (trimmed.Length > max)
            throw BlogRequestException.Invalid($"{label} tối đa {max} ký tự.");
        return trimmed;
    }

    public static int[] Ids(int[]? ids, int max = 100)
    {
        if (ids is null || ids.Length == 0 || ids.Length > max || ids.Any(id => id <= 0) ||
            ids.Distinct().Count() != ids.Length)
            throw BlogRequestException.Invalid($"Hãy chọn từ 1 đến {max} mục hợp lệ.");
        return ids;
    }

    public static string? Optional(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
