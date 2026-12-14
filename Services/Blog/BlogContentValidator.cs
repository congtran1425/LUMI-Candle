using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace LUMI_Candle.Services.Blog;

public static partial class BlogContentValidator
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const int Limit = 100;

    private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

    public static BlogContent Validate(IReadOnlyList<BlogBlock>? blocks, Func<string?, bool> isImage, bool publish)
    {
        if ((blocks?.Count ?? 0) > Limit)
            throw BlogRequestException.Invalid($"Mỗi bài được dùng tối đa {Limit} khối.");

        var result = new List<BlogBlock>();
        var headings = new List<BlogHeading>();
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        var text = new List<string>();
        foreach (var block in blocks ?? [])
        {
            try
            {
                if (block is null || block.Data.ValueKind != JsonValueKind.Object)
                    throw BlogRequestException.Invalid("Dữ liệu khối không hợp lệ.");
                var data = Normalize(block, isImage, publish, usedIds, headings, text);
                result.Add(new BlogBlock(block.Type, JsonSerializer.SerializeToElement(data, Json)));
            }
            catch (BlogRequestException error)
            {
                throw new BlogRequestException(400, $"Khối {result.Count + 1}. {error.Message}", result.Count);
            }
        }

        var plainText = string.Join("\n", text.Where(term => term.Length != 0));
        return new BlogContent(result, headings, Words().Matches(plainText).Count, plainText);
    }

    public static IReadOnlyList<BlogBlock> ReadBlocks(string json, string legacyBody)
    {
        var content = string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<BlogBlock[]>(json, Json) ?? [];
        if (content.Length != 0) return content;
        return legacyBody.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(paragraph => new BlogBlock("paragraph", JsonSerializer.SerializeToElement(new
            {
                html = WebUtility.HtmlEncode(paragraph)
            }, Json))).ToArray();
    }

    public static string CleanInlineHtml(string html)
    {
        var parser = new HtmlParser();
        using var document = parser.ParseDocument(Sanitizer.Sanitize(html));
        foreach (var anchor in document.QuerySelectorAll("a[href]"))
        {
            var href = anchor.GetAttribute("href")?.Trim() ?? "";
            // Protocol-relative URLs count as external. Backslashes and control characters
            // can be normalized into a URL with a different origin by the browser.
            if (href.Length == 0 || href.Contains('\\') || href.Any(char.IsControl) ||
                !Uri.TryCreate(href, UriKind.RelativeOrAbsolute, out var uri) ||
                (!href.StartsWith('/') && uri.IsAbsoluteUri && uri.Scheme is not ("http" or "https" or "mailto")))
            {
                anchor.RemoveAttribute("href");
                continue;
            }
            if (href.StartsWith("//", StringComparison.Ordinal) ||
                (!href.StartsWith('/') && uri.IsAbsoluteUri && uri.Scheme is "http" or "https"))
            {
                anchor.SetAttribute("target", "_blank");
                anchor.SetAttribute("rel", "nofollow noopener");
            }
        }
        return document.Body?.InnerHtml ?? "";
    }

    private static object Normalize(BlogBlock block, Func<string?, bool> isImage, bool publish,
        HashSet<string> usedIds, List<BlogHeading> headings, List<string> text)
    {
        var value = block.Data;
        string Field(string name, int length, bool required = false) => Get(value, name, length, required && publish);
        switch (block.Type)
        {
            case "paragraph":
                var html = CleanInlineHtml(Field("html", 16000));
                text.Add(Plain(html));
                var align = Field("align", 10);
                if (align is not ("" or "left" or "center" or "right")) throw BlogRequestException.Invalid("Căn lề không hợp lệ.");
                return new { html, align };
            case "heading":
                var level = Number(value, "level");
                if (level is not (2 or 3)) throw BlogRequestException.Invalid("Chọn Tiêu đề H2 hoặc H3.");
                var heading = Field("text", 220, true);
                var eyebrow = Field("eyebrow", 80);
                var baseId = BlogSlug.FromTitle(heading, 100);
                if (baseId.Length == 0) baseId = "muc";
                var id = baseId;
                for (var index = 2; !usedIds.Add(id); index++)
                    id = BlogSlug.WithSuffix(baseId, index, 100);
                if (heading.Length != 0) headings.Add(new BlogHeading(id, heading, level));
                text.Add(heading);
                return new { level, text = heading, eyebrow, id };
            case "image":
                var width = Field("width", 20);
                if (width is not ("content" or "wide"))
                    throw BlogRequestException.Invalid("Chiều rộng ảnh không hợp lệ.");
                var image = Image(value, isImage, publish);
                var caption = Field("caption", 300);
                text.Add(caption);
                return new { image.src, image.alt, caption, width };
            case "gallery":
                var items = Array(value, "items", 6, publish ? 2 : 0).Select(item => Image(item, isImage, publish)).ToArray();
                return new { items = items.Select(item => new { item.src, item.alt }).ToArray() };
            case "quote":
                var quote = Field("text", 1500, true);
                text.Add(quote);
                return new { text = quote, cite = Field("cite", 100) };
            case "steps":
                var title = Field("title", 160, true);
                var icon = Field("icon", 25);
                if (icon is not ("" or "list-check" or "mug-hot" or "seedling" or "fire"))
                    throw BlogRequestException.Invalid("Biểu tượng khung bước không hợp lệ.");
                var steps = Array(value, "items", 16, publish ? 1 : 0).Select(item => new
                {
                    bold = Get(item, "bold", 120, publish),
                    text = Get(item, "text", 1000, publish)
                }).ToArray();
                text.Add(title);
                text.AddRange(steps.Select(step => $"{step.bold} {step.text}"));
                return new { title, icon, items = steps };
            case "note":
                var tone = Field("tone", 15);
                if (tone is not ("warning" or "info")) throw BlogRequestException.Invalid("Kiểu ô lưu ý không hợp lệ.");
                var note = Field("text", 1800, true);
                var noteTitle = Field("title", 140);
                text.Add(noteTitle);
                text.Add(note);
                return new { tone, title = noteTitle, text = note };
            case "product":
                var productId = Number(value, "productId");
                if (productId < 0 || (publish && productId == 0)) throw BlogRequestException.Invalid("Hãy chọn sản phẩm.");
                return new { productId };
            case "video":
                var provider = Field("provider", 20);
                var videoId = Field("videoId", 11, true);
                if (provider != "youtube" || ((videoId.Length != 0 || publish) && !YoutubeId().IsMatch(videoId)))
                    throw BlogRequestException.Invalid("Hãy nhập mã video YouTube gồm 11 ký tự.");
                return new { provider, videoId };
            case "list":
                var style = Field("style", 2);
                if (style is not ("ol" or "ul")) throw BlogRequestException.Invalid("Kiểu danh sách không hợp lệ.");
                var entries = Array(value, "items", 30, publish ? 1 : 0).Select(item =>
                {
                    if (item.ValueKind != JsonValueKind.String) throw BlogRequestException.Invalid("Mục trong danh sách phải là văn bản.");
                    return CleanInlineHtml(BlogInput.Text(item.GetString(), 2000, "Mục trong danh sách"));
                }).ToArray();
                if (publish && entries.All(entry => string.IsNullOrWhiteSpace(Plain(entry))))
                    throw BlogRequestException.Invalid("Hãy nhập nội dung danh sách.");
                text.AddRange(entries.Select(Plain));
                return new { style, items = entries };
            case "divider":
            case "breathing":
                return new { };
            default:
                throw BlogRequestException.Invalid("Loại khối không được hỗ trợ.");
        }
    }

    private static (string src, string alt) Image(JsonElement value, Func<string?, bool> isImage, bool publish)
    {
        var src = Get(value, "src", 512, publish);
        if (src.Length != 0 && !isImage(src))
            throw BlogRequestException.Invalid("Chọn ảnh đã tải lên hoặc ảnh trong thư viện.");
        return (src, Get(value, "alt", 250, publish));
    }

    private static string Get(JsonElement value, string property, int max, bool required)
    {
        var element = Property(value, property);
        if (element.ValueKind is not (JsonValueKind.String or JsonValueKind.Null or JsonValueKind.Undefined))
            throw BlogRequestException.Invalid($"Trường «{property}» phải là văn bản.");
        var text = BlogInput.Text(element.ValueKind == JsonValueKind.String ? element.GetString() : null, max, $"Trường «{property}»");
        if (required && text.Length == 0)
            throw BlogRequestException.Invalid(property == "alt" ? "Hãy nhập mô tả thay thế cho ảnh." : $"Hãy điền trường «{property}».");
        return text;
    }

    private static JsonElement Property(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value : default;

    private static int Number(JsonElement value, string property)
    {
        var element = Property(value, property);
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var result))
            throw BlogRequestException.Invalid($"Trường «{property}» phải là số nguyên.");
        return result;
    }

    private static JsonElement[] Array(JsonElement value, string property, int max, int min)
    {
        var element = Property(value, property);
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() < min || element.GetArrayLength() > max)
            throw BlogRequestException.Invalid($"Danh sách cần từ {min} đến {max} mục.");
        return element.EnumerateArray().ToArray();
    }

    private static string Plain(string html)
    {
        using var document = new HtmlParser().ParseDocument(html.Replace("<br>", " ", StringComparison.OrdinalIgnoreCase));
        return document.Body?.TextContent ?? "";
    }

    private static HtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();
        sanitizer.AllowedTags.UnionWith(["b", "strong", "i", "em", "u", "a", "br"]);
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedAttributes.Add("href");
        sanitizer.AllowedSchemes.Clear();
        sanitizer.AllowedSchemes.UnionWith(["http", "https", "mailto"]);
        sanitizer.UriAttributes.Clear();
        sanitizer.UriAttributes.Add("href");
        return sanitizer;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{11}\z", RegexOptions.CultureInvariant)]
    private static partial Regex YoutubeId();
}
