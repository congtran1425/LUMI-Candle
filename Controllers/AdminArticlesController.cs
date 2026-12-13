using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[Route("Admin/Articles")]
[Authorize(Policy = AdminAccessOptions.Policy)]
[AutoValidateAntiforgeryToken]
[RequestSizeLimit(262144)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminArticlesController(ApplicationDbContext db) : Controller
{
    private static readonly Regex SlugFormat = new("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.NonBacktracking);
    private static readonly Regex SlugSeparator = new("[^a-z0-9]+", RegexOptions.NonBacktracking);

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await db.RelaxArticles.AsNoTracking()
            .OrderByDescending(article => article.UpdatedAt)
            .ThenByDescending(article => article.Id)
            .Select(article => new AdminRelaxArticleRow(article.Id, article.Title, article.Slug, article.Category, article.PublishedAt))
            .ToListAsync(cancellationToken));

    [HttpGet("Create")]
    public IActionResult Create() => View("Editor", new AdminRelaxArticleInput());

    [HttpPost("Create")]
    public Task<IActionResult> Create(AdminRelaxArticleInput input, string? intent, CancellationToken cancellationToken) =>
        SaveAsync(new RelaxArticleEntry(), input, intent, cancellationToken);

    [HttpGet("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var entry = await db.RelaxArticles.AsNoTracking().SingleOrDefaultAsync(article => article.Id == id, cancellationToken);
        if (entry is null)
            return NotFound();

        return Editor(new AdminRelaxArticleInput
        {
            Title = entry.Title,
            Category = entry.Category,
            Excerpt = entry.Excerpt,
            Body = entry.Body,
            CoverPath = entry.CoverPath,
            IsFeatured = entry.IsFeatured,
            Version = Convert.ToBase64String(entry.RowVersion)
        }, entry);
    }

    [HttpPost("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int id, AdminRelaxArticleInput input, string? intent, CancellationToken cancellationToken)
    {
        var entry = await db.RelaxArticles.SingleOrDefaultAsync(article => article.Id == id, cancellationToken);
        if (entry is null)
            return NotFound();

        var version = new byte[8];
        if (!Convert.TryFromBase64String(input.Version ?? string.Empty, version, out var bytesWritten) ||
            bytesWritten != version.Length)
        {
            ModelState.AddModelError(string.Empty, "Phiên chỉnh sửa không hợp lệ. Hãy mở lại bài viết.");
            return Editor(input, entry);
        }

        db.Entry(entry).Property(article => article.RowVersion).OriginalValue = version;
        return await SaveAsync(entry, input, intent, cancellationToken);
    }

    private async Task<IActionResult> SaveAsync(
        RelaxArticleEntry entry, AdminRelaxArticleInput input, string? intent, CancellationToken cancellationToken)
    {
        var isNew = entry.Id == 0;
        var publish = intent == "publish";
        if (intent is not ("draft" or "publish"))
            ModelState.AddModelError(string.Empty, "Hãy chọn lưu bản nháp hoặc xuất bản.");

        var title = input.Title?.Trim() ?? string.Empty;
        var topic = input.Category?.Trim() ?? string.Empty;
        var excerpt = input.Excerpt?.Trim() ?? string.Empty;
        var body = input.Body?.ReplaceLineEndings("\n").Trim() ?? string.Empty;
        var cover = input.CoverPath ?? string.Empty;
        var slug = isNew ? GetSlug(input.Slug, title) : entry.Slug;

        if (isNew && (slug.Length > RelaxArticleEntry.SlugLimit || !SlugFormat.IsMatch(slug)))
            ModelState.AddModelError(nameof(input.Slug), "Đường dẫn chỉ dùng chữ thường, số và dấu gạch ngang ở giữa.");

        if ((publish || topic.Length != 0) && !AdminRelaxArticleInput.Topics.Contains(topic, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(input.Category), "Hãy chọn một chủ đề trong danh sách.");

        if ((publish || cover.Length != 0) && !AdminRelaxArticleInput.Covers.Any(option => option.Path == cover))
            ModelState.AddModelError(nameof(input.CoverPath), "Hãy chọn một ảnh bìa trong thư viện.");

        if (publish && excerpt.Length == 0)
            ModelState.AddModelError(nameof(input.Excerpt), "Hãy nhập lời dẫn trước khi xuất bản.");

        if (publish && body.Length == 0)
            ModelState.AddModelError(nameof(input.Body), "Hãy nhập nội dung trước khi xuất bản.");

        if (!ModelState.IsValid)
            return Editor(input, entry);

        var now = DateTimeOffset.UtcNow;
        entry.Slug = slug;
        entry.Title = title;
        entry.Category = topic;
        entry.Excerpt = excerpt;
        entry.Body = body;
        entry.CoverPath = cover;
        entry.ReadMinutes = Math.Max(1, (body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length + 179) / 180);
        entry.IsFeatured = input.IsFeatured;
        entry.PublishedAt = publish ? entry.PublishedAt ?? now : null;
        entry.UpdatedAt = now;

        if (isNew)
            db.RelaxArticles.Add(entry);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, "Bài viết đã thay đổi trong phiên khác. Hãy mở lại bài mới nhất trước khi lưu.");
            Response.StatusCode = StatusCodes.Status409Conflict;
            var latest = await db.RelaxArticles.AsNoTracking()
                .SingleOrDefaultAsync(article => article.Id == entry.Id, cancellationToken);
            return Editor(input, latest ?? entry);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            ModelState.AddModelError(nameof(input.Slug), "Đường dẫn này đã được dùng. Hãy chọn đường dẫn khác.");
            return Editor(input, entry);
        }

        TempData["ArticleNotice"] = publish ? "Đã lưu và xuất bản bài viết." : "Đã lưu bản nháp.";
        return RedirectToAction(nameof(Edit), new { id = entry.Id });
    }

    private static string GetSlug(string? input, string title)
    {
        if (!string.IsNullOrWhiteSpace(input))
            return input.Trim().ToLowerInvariant();

        var slug = SlugSeparator.Replace(VietnameseText.WithoutDiacritics(title), "-").Trim('-');
        return slug.Length > RelaxArticleEntry.SlugLimit
            ? slug[..RelaxArticleEntry.SlugLimit].TrimEnd('-')
            : slug;
    }

    private ViewResult Editor(AdminRelaxArticleInput input, RelaxArticleEntry entry)
    {
        input.ArticleId = entry.Id == 0 ? null : entry.Id;
        input.CurrentSlug = entry.Id == 0 ? null : entry.Slug;
        input.IsPublished = entry.PublishedAt.HasValue;
        return View("Editor", input);
    }
}
