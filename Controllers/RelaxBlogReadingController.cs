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
    BlogPreview previews, ICustomerCatalogService catalog, TimeProvider clock) : Controller
{
    [HttpGet("Home/Relax/{slug}", Name = "relax-article")]
    [HttpGet("goc-thu-gian/{slug}", Name = "blog-public-alias")]
    public async Task<IActionResult> Read(string slug, string? preview, CancellationToken token)
    {
        var (entry, draft, allowGuests) = await FindArticleAsync(slug, preview, token);
        ViewData["IsRelaxPage"] = true;
        if (entry is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            ViewData["Title"] = "Không tìm thấy bài viết";
            return View("~/Views/Home/RelaxArticle.cshtml");
        }

        if (preview is null && entry.Slug != slug)
            return RedirectToRoute("relax-article", new { slug = entry.Slug });

        BlogPublicDiscussion? discussion = null;
        if (preview is null)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var visitor = BlogAudienceService.VisitorKey(HttpContext, userId);
            var comments = await community.PublicCommentsAsync(entry.Id, visitor, 1, oldest: false, token);
            var reactions = await audience.ReactionsAsync(entry.Id, visitor, token);
            discussion = new BlogPublicDiscussion(comments.Items, comments.Total, comments.Remaining, reactions);
            await audience.CountViewAsync(entry.Id, HttpContext, userId, token);
        }
        var blocks = draft?.Content ?? BlogContentValidator.ReadBlocks(entry.ContentJson, entry.Body).ToArray();
        var content = BlogContentValidator.Validate(blocks, _ => true, false);
        var related = draft?.Products ?? entry.RelatedProducts.OrderBy(p => p.SortOrder)
            .Select(p => new BlogProductInput(p.ProductId, p.IsMentioned)).ToArray();
        var productIds = BlogArticleService.ProductIds(blocks).Concat(related.Select(p => p.ProductId)).Distinct().ToArray();
        var available = (await catalog.GetActiveProductsAsync(productIds, token)).ToDictionary(product => product.Id);
        var products = available.Values.ToDictionary(product => product.Id, product => new BlogProductChoice(
            product.Id, product.Sku, product.Name, product.BasePrice, product.Variants.Sum(variant => variant.Stock), product.ImagePath, 0));
        var category = draft?.CategoryId is int id
            ? await db.BlogCategories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token)
            : entry.BlogCategory;
        var suggested = related.Where(item => available.ContainsKey(item.ProductId)).Take(4)
            .Select(item => new BlogSuggestedProduct(available[item.ProductId], item.IsMentioned)).ToArray();
        var title = draft?.Title ?? entry.Title;
        var model = new BlogReadingPage(entry.Slug, title, category?.Name ?? entry.Category, draft?.Excerpt ?? entry.Excerpt,
            draft?.CoverImagePath ?? entry.CoverPath, draft?.CoverAlt ?? entry.CoverAlt, draft?.AuthorName ?? entry.AuthorName,
            content.WordCount == 0 ? Math.Max(entry.ReadMinutes, 1) : content.ReadMinutes, draft?.ShowToc ?? entry.ShowToc,
            entry.AllowComments, allowGuests, preview is not null,
            entry.PublishedAt, draft?.SeoTitle ?? entry.SeoTitle, draft?.SeoDescription ?? entry.SeoDescription,
            content.Blocks, content.Headings, products, suggested, category?.Slug, category?.ColorKey, entry.UpdatedAt, discussion);
        ViewData["Title"] = model.SeoTitle ?? title;
        return View("~/Views/Home/RelaxArticle.cshtml", model);
    }

    private async Task<(RelaxArticleEntry? Entry, BlogArticleInput? Draft, bool AllowGuests)> FindArticleAsync(string slug, string? preview, CancellationToken token)
    {
        if (preview is not null)
        {
            var id = previews.Read(preview, User.FindFirstValue(ClaimTypes.NameIdentifier));
            if (id is null || !(await authorization.AuthorizeAsync(User, AdminAccessOptions.Policy)).Succeeded) return (null, null, false);
            var entry = await db.RelaxArticles.AsNoTracking().Include(x => x.BlogCategory).Include(x => x.RelatedProducts)
                .SingleOrDefaultAsync(x => x.Id == id && x.TrashedAt == null && x.Slug == slug, token);
            var working = entry?.WorkingDraftJson is { } json ? JsonSerializer.Deserialize<BlogArticleInput>(json, BlogContentValidator.Json) : null;
            return (entry, working, false);
        }

        var publicArticles = articles.PublicArticles(clock.GetUtcNow()).Include(x => x.BlogCategory).Include(x => x.RelatedProducts);
        var current = await publicArticles.Where(x => x.Slug == slug)
            .Select(article => new
            {
                Article = article,
                AllowGuests = db.BlogSettings.Any(settings => settings.Id == 1 && settings.AllowGuestComments)
            }).SingleOrDefaultAsync(token);
        if (current != null) return (current.Article, null, current.AllowGuests);

        var alias = db.BlogArticleSlugAliases.Where(x => x.Slug == slug).Select(x => x.ArticleId);
        return (await publicArticles.SingleOrDefaultAsync(x => alias.Contains(x.Id), token), null, false);
    }


}
