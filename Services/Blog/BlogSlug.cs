using System.Text.RegularExpressions;

namespace LUMI_Candle.Services.Blog;

public static partial class BlogSlug
{
    public static string FromTitle(string value, int maxLength = 220)
    {
        var slug = Separator().Replace(VietnameseText.WithoutDiacritics(value).ToLowerInvariant(), "-").Trim('-');
        return slug.Length > maxLength ? slug[..maxLength].TrimEnd('-') : slug;
    }

    public static bool IsValid(string? slug, int limit = 220) =>
        slug is not null && slug.Length <= limit && Valid().IsMatch(slug);

    public static string WithSuffix(string slug, int number, int limit)
    {
        var suffix = $"-{number}";
        return slug[..Math.Min(slug.Length, limit - suffix.Length)].TrimEnd('-') + suffix;
    }

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Separator();

    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Valid();
}
