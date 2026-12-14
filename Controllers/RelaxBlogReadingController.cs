using System.Security.Claims;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Blog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace LUMI_Candle.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RelaxBlogReadingController(ApplicationDbContext db, BlogArticleService articles,
    BlogCommentModerationService community, BlogAudienceService audience, IAuthorizationService authorization,
    BlogPreview previews, ProductImageStore images, ICustomerCatalogService catalog, TimeProvider clock) : Controller
{
    [HttpGet("Home/Relax/{slug}", Name = "relax-article")]
    [HttpGet("goc-thu-gian/{slug}", Name = "blog-public-alias")]
    public async Task<IActionResult> Read(string slug, string? preview, CancellationToken token)
    {
        var (entry, draft) = await FindArticleAsync(slug, preview, token);
        ViewData["IsRelaxPage"] = true;
        if (entry is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            ViewData["Title"] = "Không tìm thấy bài viết";
            return View("~/Views/Home/RelaxArticle.cshtml");
        }

        if (preview is null && entry.Slug != slug)
            return RedirectToRoute("relax-article", new { slug = entry.Slug });

        if (preview is null) await audience.CountViewAsync(entry.Id, HttpContext, User.FindFirstValue(ClaimTypes.NameIdentifier), token);
        var blocks = draft?.Content ?? BlogContentValidator.ReadBlocks(entry.ContentJson, entry.Body).ToArray();
        var content = BlogContentValidator.Validate(blocks, _ => true, false);
        var related = draft?.Products ?? entry.RelatedProducts.OrderBy(p => p.SortOrder)
            .Select(p => new BlogProductInput(p.ProductId, p.IsMentioned)).ToArray();
        var productIds = BlogArticleService.ProductIds(blocks).Concat(related.Select(p => p.ProductId)).Distinct().ToArray();
        var products = await GetProductsAsync(productIds, token);
        var category = draft?.CategoryId is int id
            ? await db.BlogCategories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token)
            : entry.BlogCategory;
        var suggested = new List<BlogSuggestedProduct>();
        foreach (var item in related.Where(item => products.ContainsKey(item.ProductId)).Take(4))
        {
            if (await catalog.GetActiveProductAsync(item.ProductId, token) is { } product)
                suggested.Add(new BlogSuggestedProduct(product, item.IsMentioned));
        }
        var title = draft?.Title ?? entry.Title;
        var model = new BlogReadingPage(entry.Slug, title, category?.Name ?? entry.Category, draft?.Excerpt ?? entry.Excerpt,
            draft?.CoverImagePath ?? entry.CoverPath, draft?.CoverAlt ?? entry.CoverAlt, draft?.AuthorName ?? entry.AuthorName,
            content.WordCount == 0 ? Math.Max(entry.ReadMinutes, 1) : content.ReadMinutes, draft?.ShowToc ?? entry.ShowToc,
            entry.AllowComments, preview is null && (await community.SettingsAsync(token)).AllowGuestComments, preview is not null,
            entry.PublishedAt, draft?.SeoTitle ?? entry.SeoTitle, draft?.SeoDescription ?? entry.SeoDescription,
            content.Blocks, content.Headings, products, suggested, category?.Slug, category?.ColorKey, entry.UpdatedAt);
        ViewData["Title"] = model.SeoTitle ?? title;
        return View("~/Views/Home/RelaxArticle.cshtml", model);
    }

    private async Task<(RelaxArticleEntry? Entry, BlogArticleInput? Draft)> FindArticleAsync(string slug, string? preview, CancellationToken token)
    {
        if (preview is not null)
        {
            var id = previews.Read(preview, User.FindFirstValue(ClaimTypes.NameIdentifier));
            if (id is null || !(await authorization.AuthorizeAsync(User, AdminAccessOptions.Policy)).Succeeded) return (null, null);
            var entry = await db.RelaxArticles.AsNoTracking().Include(x => x.BlogCategory).Include(x => x.RelatedProducts)
                .SingleOrDefaultAsync(x => x.Id == id && x.TrashedAt == null && x.Slug == slug, token);
            var working = entry?.WorkingDraftJson is { } json ? JsonSerializer.Deserialize<BlogArticleInput>(json, BlogContentValidator.Json) : null;
            return (entry, working);
        }

        var publicArticles = articles.PublicArticles(clock.GetUtcNow()).Include(x => x.BlogCategory).Include(x => x.RelatedProducts);
        var current = await publicArticles.SingleOrDefaultAsync(x => x.Slug == slug, token);
        if (current != null) return (current, null);
        var alias = await db.BlogArticleSlugAliases.Where(x => x.Slug == slug).Select(x => (int?)x.ArticleId).SingleOrDefaultAsync(token);
        return (alias == null ? null : await publicArticles.SingleOrDefaultAsync(x => x.Id == alias, token), null);
    }

    private async Task<Dictionary<int, BlogProductChoice>> GetProductsAsync(int[] ids, CancellationToken token)
    {
        var choices = await BlogArticleService.QueryProducts(db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.ProductId) && p.IsActive && p.Variants.Any(v => v.IsActive))).ToListAsync(token);
        return choices.ToDictionary(p => p.ProductId, p => p with { Image = images.Resolve(p.Image) });
    }
}
