using System.Security.Claims;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Services.Blog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[Route("Admin/Blog")]
[Authorize(Policy = AdminAccessOptions.Policy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AutoValidateAntiforgeryToken]
[BlogRequest]
public sealed class AdminBlogController(ApplicationDbContext db, BlogArticleService articles, BlogCategoryService categories,
    BlogCommentModerationService comments, BlogMediaStorage media, BlogPreview preview) : Controller
{
    private string? AdminId => User.FindFirstValue(ClaimTypes.NameIdentifier);

    [HttpGet("Articles", Name = "admin-blog-list")]
    [HttpGet("/Admin/Articles")]
    public IActionResult Articles() => View();

    [HttpGet("Articles/New", Name = "admin-blog-new")]
    [HttpGet("/Admin/Articles/Create")]
    public IActionResult New() => View("Editor", (int?)null);

    [HttpGet("Articles/{id:int}/Edit", Name = "admin-blog-edit")]
    [HttpGet("/Admin/Articles/{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, CancellationToken token) =>
        await db.RelaxArticles.AnyAsync(x => x.Id == id, token) ? View("Editor", (int?)id) : NotFound();

    [HttpPost("/Admin/Articles/Create")]
    [HttpPost("/Admin/Articles/{id:int}/Edit")]
    public IActionResult LegacyForm() =>
        Conflict(new { message = "Trình soạn bài đã được cập nhật. Hãy tải lại trang để tiếp tục." });

    [HttpGet("Articles/Data")]
    public async Task<IActionResult> ArticleData(string? status, int? categoryId, string? q, string? sort, int page, CancellationToken token) =>
        Ok(await articles.ListAsync(status, categoryId, q, sort, page, token));

    [HttpGet("Articles/Data/{id:int}")]
    public async Task<IActionResult> Article(int id, CancellationToken token) => Ok(await articles.GetAsync(id, token));

    [HttpPost("Articles/Data")]
    [HttpPut("Articles/Data/{id:int}")]
    public async Task<IActionResult> SaveArticle(int? id, [FromBody] BlogArticleInput input, CancellationToken token) =>
        Ok(await articles.GetAsync(await articles.SaveAsync(id, input, AdminId, token), token));

    [HttpPut("Articles/Data/{id:int}/QuickEdit")]
    public async Task<IActionResult> QuickEdit(int id, [FromBody] BlogQuickEditInput input, CancellationToken token)
    {
        await articles.QuickEditAsync(id, input, token);
        return Ok(new { saved = true });
    }

    [HttpPost("Articles/Data/{id:int}/Status")]
    public async Task<IActionResult> ArticleStatus(int id, [FromBody] BlogArticleStatusInput input, CancellationToken token)
    {
        await articles.ChangeStatusAsync(id, input, token);
        return Ok(new { saved = true });
    }

    [HttpPost("Articles/Data/Bulk")]
    public async Task<IActionResult> BulkArticles([FromBody] BlogBulkInput input, CancellationToken token)
    {
        await articles.BulkAsync(input, token);
        return Ok(new { saved = true });
    }

    [HttpPost("Articles/Data/{id:int}/Duplicate")]
    public async Task<IActionResult> Duplicate(int id, CancellationToken token) =>
        Ok(new { id = await articles.DuplicateAsync(id, AdminId, token) });

    [HttpDelete("Articles/Data/{id:int}")]
    public async Task<IActionResult> DeleteArticle(int id, CancellationToken token)
    {
        await articles.DeleteAsync(id, token);
        return Ok(new { deleted = true });
    }

    [HttpGet("Articles/Slug/Check")]
    public async Task<IActionResult> CheckSlug(string? slug, int? excludeId, CancellationToken token) =>
        Ok(new { available = await articles.SlugAvailableAsync(slug, excludeId, token) });

    [HttpPost("Articles/{id:int}/Preview")]
    public async Task<IActionResult> Preview(int id, CancellationToken token)
    {
        var slug = await db.RelaxArticles.Where(x => x.Id == id && x.TrashedAt == null).Select(x => x.Slug).SingleOrDefaultAsync(token);
        if (slug is null) return NotFound();
        var url = Url.RouteUrl("blog-public-alias", new { slug, preview = preview.Create(id, AdminId) });
        return Ok(new { url });
    }

    [HttpGet("Media")]
    public IActionResult MediaLibrary() => Ok(media.List());

    [HttpPost("Media")]
    [RequestSizeLimit(BlogMediaStorage.MaxBytes + 256 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = BlogMediaStorage.MaxBytes + 256 * 1024)]
    public async Task<IActionResult> Upload([FromForm] IFormFile? file, CancellationToken token) =>
        Ok(await media.SaveAsync(file, token));

    [HttpGet("Products/Search")]
    public async Task<IActionResult> Products(string? q, CancellationToken token) => Ok(await articles.SearchProductsAsync(q, token));

    [HttpGet("Products/Suggestions")]
    public async Task<IActionResult> Suggestions([FromQuery] int[]? ids, CancellationToken token) =>
        Ok(await articles.SuggestProductsAsync(ids, token));

    [HttpGet("Categories", Name = "admin-blog-categories")]
    public IActionResult Categories() => View();

    [HttpGet("Categories/Data")]
    public async Task<IActionResult> CategoryData(CancellationToken token) => Ok(await categories.ListAsync(token));

    [HttpPost("Categories/Data")]
    [HttpPut("Categories/Data/{id:int}")]
    public async Task<IActionResult> SaveCategory(int? id, [FromBody] BlogCategoryInput input, CancellationToken token) =>
        Ok(await categories.SaveAsync(id, input, token));

    [HttpDelete("Categories/Data/{id:int}")]
    public async Task<IActionResult> DeleteCategory(int id, [FromBody] BlogCategoryRemoveInput input, CancellationToken token)
    {
        await categories.RemoveAsync(id, input.MoveToCategoryId, token);
        return Ok(new { deleted = true });
    }

    [HttpPost("Categories/Data/Reorder")]
    public async Task<IActionResult> ReorderCategories([FromBody] BlogCategoryOrderInput input, CancellationToken token)
    {
        await categories.ReorderAsync(input.Ids, token);
        return Ok(new { saved = true });
    }

    [HttpGet("Comments", Name = "admin-blog-comments")]
    public IActionResult Comments() => View();

    [HttpGet("Comments/Data")]
    public async Task<IActionResult> CommentData(string? status, int? articleId, string? q, int page, CancellationToken token) =>
        Ok(await comments.ListAsync(status, articleId, q, page, token));

    [HttpPost("Comments/Data/{id:int}/{operation:regex(^(approve|hide|spam)$)}")]
    public async Task<IActionResult> CommentState(int id, string operation, [FromBody] BlogModerationInput? input, CancellationToken token)
    {
        await comments.ModerateAsync([id], operation, AdminId, input?.BlockUser == true, token);
        return Ok(new { saved = true });
    }

    [HttpPost("Comments/Data/{id:int}/Reply")]
    public async Task<IActionResult> Reply(int id, [FromBody] BlogReplyInput input, CancellationToken token)
    {
        await comments.ReplyAsync(id, input.Content, AdminId, token);
        return Ok(new { saved = true });
    }

    [HttpDelete("Comments/Data/{id:int}")]
    public async Task<IActionResult> DeleteComment(int id, CancellationToken token)
    {
        await comments.ModerateAsync([id], "delete", AdminId, false, token);
        return Ok(new { deleted = true });
    }

    [HttpPost("Comments/Data/Bulk")]
    public async Task<IActionResult> BulkComments([FromBody] BlogBulkInput input, CancellationToken token)
    {
        await comments.ModerateAsync(BlogInput.Ids(input.Ids), input.Action, AdminId, false, token);
        return Ok(new { saved = true });
    }

    [HttpGet("Comments/Settings")]
    public async Task<IActionResult> CommentSettings(CancellationToken token) => Ok(await comments.SettingsAsync(token));

    [HttpPut("Comments/Settings")]
    public async Task<IActionResult> SaveCommentSettings([FromBody] BlogSettingsInput input, CancellationToken token)
    {
        await comments.SaveSettingsAsync(input, token);
        return Ok(new { saved = true });
    }

    [HttpGet("Reactions/Summary")]
    public async Task<IActionResult> Reactions(int days = 7, CancellationToken token = default) =>
        Ok(await comments.ReactionSummaryAsync(days, token));
}
