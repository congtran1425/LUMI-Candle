using LUMI_Candle.Services.Blog;

namespace LUMI_Candle.Models;

public sealed record BlogReadingPage(
    string Slug, string Title, string Category, string Excerpt, string ImageUrl, string? CoverAlt,
    string Author, int ReadMinutes, bool ShowToc, bool AllowComments, bool AllowGuests, bool Preview,
    DateTimeOffset? PublishedAt, string? SeoTitle, string? SeoDescription, IReadOnlyList<BlogBlock> Blocks,
    IReadOnlyList<BlogHeading> Headings, IReadOnlyDictionary<int, BlogProductChoice> Products,
    IReadOnlyList<BlogSuggestedProduct> SuggestedProducts, string? CategorySlug, string? CategoryColor, DateTimeOffset UpdatedAt, BlogPublicDiscussion? Discussion);

public sealed record BlogSuggestedProduct(CustomerProduct Product, bool IsMentioned);
