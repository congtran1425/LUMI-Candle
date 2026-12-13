using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database.Blog;
using LUMI_Candle.Services.Blog;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class AdminAuthorizationTests
{
    [Theory]
    [InlineData("Lần đốt đầu tiên", "lan-dot-dau-tien")]
    [InlineData("Đàn hương", "dan-huong")]
    public void Blog_slugs_preserve_vietnamese_words(string title, string expected)
    {
        Assert.Equal(expected, BlogSlug.FromTitle(title));
        Assert.Equal(expected + "-2", BlogSlug.WithSuffix(expected, 2, 120));
    }

    [Fact]
    public void Blog_formats_only_supported_content_and_gives_headings_unique_ids()
    {
        var content = BlogContentValidator.Validate([
            Block("heading", new { level = 2, text = "Đàn hương" }),
            Block("heading", new { level = 3, text = "Đàn hương" }),
            Block("paragraph", new { html = "<strong>Nến thơm</strong><p class=\"test\">Thư giãn</p>" })
        ], _ => true, true);
        Assert.Equal(new[] { "dan-huong", "dan-huong-2" }, content.Headings.Select(heading => heading.Id));
        Assert.Equal("<strong>Nến thơm</strong>", content.Blocks[2].Data.GetProperty("html").GetString());
        Assert.Equal(1, content.ReadMinutes);
        Assert.Throws<BlogRequestException>(() => BlogContentValidator.Validate([Block("unknown", new { })], _ => true, false));
        Assert.Throws<BlogRequestException>(() =>
            BlogContentValidator.Validate([Block("image", new { src = "/images/example.webp", width = "content", alt = "" })], _ => true, true));
    }

    [Fact]
    public void Blog_comment_rules_hold_links_and_blocked_words_even_for_buyers()
    {
        var settings = new BlogSettings { BlockedKeywords = "rao vặt, nội dung lặp" };
        Assert.Equal(BlogCommentState.Approved, BlogCommentModerationService.Evaluate(settings, "Một bài viết hay.", true).State);
        Assert.Equal(BlogCommentState.Pending, BlogCommentModerationService.Evaluate(settings, "Một bài viết hay.", false).State);
        Assert.Equal("Chứa 1 đường dẫn", BlogCommentModerationService.Evaluate(settings, "Tham khảo https://example.com/.", true).Reason);
        var blocked = BlogCommentModerationService.Evaluate(settings, "Đăng rao vặt", true);
        Assert.Equal(BlogCommentState.Pending, blocked.State);
        Assert.Contains("rao vặt", blocked.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Blog_admin_draft_publication_reorder_and_category_cleanup_use_sql_server()
    {
        const string adminPath = "/Admin/Blog";
        using var factory = CreateFactory("Development", requireAuthentication: false);
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = true });
        var token = ReadAntiforgeryToken(await client.GetStringAsync(adminPath + "/Articles/New"));
        var category = await ExpectJson(await PostWithToken(client, adminPath + "/Categories/Data", token,
            JsonContent.Create(new BlogCategoryInput("QA " + Guid.NewGuid().ToString("N"), null, null, "sage", null))), HttpStatusCode.OK);
        var categoryId = category.GetProperty("id").GetInt32();
        var title = "QA Blog " + Guid.NewGuid().ToString("N");
        var editedSlug = BlogSlug.FromTitle(title) + "-chinh-sua";
        const string cover = "/images/lumi/relax/evening-reading.webp";
        var search = await client.GetFromJsonAsync<JsonElement>(adminPath + "/Products/Search?q=CANDLE-LAV");
        var product = Assert.Single(search.EnumerateArray());
        Assert.Equal("CANDLE-LAV-001", product.GetProperty("sku").GetString());
        var suggestions = await client.GetFromJsonAsync<JsonElement>(adminPath + "/Products/Suggestions?ids=" + product.GetProperty("productId").GetInt32());
        Assert.Equal("CANDLE-LAV-001", suggestions[0].GetProperty("sku").GetString());
        BlogBlock heading = Block("heading", new { level = 2, text = "Thắp nến" });
        BlogBlock paragraph = Block("paragraph", new { html = "<strong>Ngồi lại vài phút.</strong>" });
        BlogBlock image = Block("image", new { src = cover, alt = "Ánh nến cạnh quyển sách", width = "content" });

        var request = new BlogArticleInput(title, null, "Một bài viết thử.", cover, categoryId,
            [heading, paragraph, image], [], CoverAlt: "Nến và một cuốn sách");
        var created = await ExpectJson(await PostWithToken(client, adminPath + "/Articles/Data", token, JsonContent.Create(request)), HttpStatusCode.OK);
        var id = created.GetProperty("id").GetInt32();
        var articlePath = adminPath + "/Articles/Data/" + id;
        var savedInput = created.GetProperty("input");
        var version = savedInput.GetProperty("rowVersion").GetString();
        var publicPath = "/Home/Relax/" + savedInput.GetProperty("slug").GetString();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(publicPath)).StatusCode);
        var scheduled = await ExpectJson(await PostWithToken(client, articlePath, token, JsonContent.Create(request with
        {
            Slug = savedInput.GetProperty("slug").GetString(),
            Content = [image, heading, paragraph],
            Status = "scheduled",
            PublishedAt = DateTimeOffset.UtcNow.AddHours(2),
            RowVersion = version
        }), HttpMethod.Put), HttpStatusCode.OK);
        Assert.Equal("scheduled", scheduled.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(publicPath)).StatusCode);

        var nextVersion = scheduled.GetProperty("input").GetProperty("rowVersion").GetString();
        using var stale = await PostWithToken(client, articlePath, token, JsonContent.Create(request with { RowVersion = version }), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var publish = await ExpectJson(await PostWithToken(client, articlePath, token, JsonContent.Create(request with
        {
            Slug = editedSlug, Status = "published", PublishedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            Content = [image, heading, paragraph], RowVersion = nextVersion
        }), HttpMethod.Put), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(publicPath)).StatusCode);
        var publicNew = "/Home/Relax/" + editedSlug;
        var page = await client.GetStringAsync(publicNew);
        Assert.Contains("id=\"thap-nen\"", page, StringComparison.Ordinal);
        Assert.True(page.IndexOf("class=\"reading-figure", StringComparison.Ordinal) <
            page.IndexOf("id=\"thap-nen\"", StringComparison.Ordinal));

        var liveVersion = publish.GetProperty("input").GetProperty("rowVersion").GetString();
        var stage = await ExpectJson(await PostWithToken(client, articlePath, token, JsonContent.Create(request with
        {
            Slug = editedSlug, Title = "QA Bản tự lưu", RowVersion = liveVersion, Autosave = true
        }), HttpMethod.Put), HttpStatusCode.OK);
        Assert.Contains(title, await client.GetStringAsync(publicNew), StringComparison.Ordinal);

        var quickSlug = editedSlug + "-sua-nhanh";
        var quickTitle = title + " đã sửa";
        var quickPath = articlePath + "/QuickEdit";
        var quick = new BlogQuickEditInput(quickTitle, quickSlug, categoryId, "Tác giả QA", liveVersion);
        using var staleQuick = await PostWithToken(client, quickPath, token, JsonContent.Create(quick), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, staleQuick.StatusCode);
        await ExpectJson(await PostWithToken(client, quickPath, token, JsonContent.Create(quick with
        {
            RowVersion = stage.GetProperty("input").GetProperty("rowVersion").GetString()
        }), HttpMethod.Put), HttpStatusCode.OK);
        using var redirected = await client.GetAsync(publicNew);
        Assert.Equal(HttpStatusCode.Redirect, redirected.StatusCode);
        publicNew = "/Home/Relax/" + quickSlug;
        Assert.Contains(quickTitle, WebUtility.HtmlDecode(await client.GetStringAsync(publicNew)), StringComparison.Ordinal);
        var working = await client.GetFromJsonAsync<JsonElement>(articlePath);
        Assert.Equal("QA Bản tự lưu", working.GetProperty("input").GetProperty("title").GetString());
        Assert.Equal(quickSlug, working.GetProperty("input").GetProperty("slug").GetString());
        Assert.Equal("heading", working.GetProperty("input").GetProperty("content")[0].GetProperty("type").GetString());
        var preview = await ExpectJson(await PostWithToken(client, adminPath + "/Articles/" + id + "/Preview", token), HttpStatusCode.OK);
        Assert.Contains("QA B", WebUtility.HtmlDecode(await client.GetStringAsync(preview.GetProperty("url").GetString()!)), StringComparison.Ordinal);

        var categoryPath = adminPath + "/Categories/Data/" + categoryId;
        using var refused = await PostWithToken(client, categoryPath, token, JsonContent.Create(new BlogCategoryRemoveInput(null)), HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>(adminPath + "/Categories/Data");
        var targetId = list.EnumerateArray().First(x => x.GetProperty("id").GetInt32() != categoryId).GetProperty("id").GetInt32();
        await ExpectJson(await PostWithToken(client, categoryPath, token, JsonContent.Create(new BlogCategoryRemoveInput(targetId)), HttpMethod.Delete), HttpStatusCode.OK);
        var reloaded = await client.GetFromJsonAsync<JsonElement>(articlePath);
        Assert.Equal(targetId, reloaded.GetProperty("input").GetProperty("categoryId").GetInt32());

        await ExpectJson(await PostWithToken(client, adminPath + "/Articles/Data/Bulk", token,
            JsonContent.Create(new BlogBulkInput([id], "trashed", null))), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(publicNew)).StatusCode);
        await ExpectJson(await PostWithToken(client, articlePath, token, method: HttpMethod.Delete), HttpStatusCode.OK);
    }

    private static BlogBlock Block(string type, object data) => new(type, JsonSerializer.SerializeToElement(data));

    private static async Task<JsonElement> ExpectJson(HttpResponseMessage response, HttpStatusCode status)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == status, $"Expected {status}, received {response.StatusCode}. {body[..Math.Min(body.Length, 1200)]}");
            return JsonSerializer.Deserialize<JsonElement>(body);
        }
    }
}
