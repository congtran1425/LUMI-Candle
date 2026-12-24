using LUMI_Candle.Data;
using LUMI_Candle.Models.Database.Blog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LUMI_Candle.Services.Blog;

public sealed record BlogCategoryRow(int Id, string Name, string Slug, string? Description, string ColorKey,
    string? CoverImagePath, int SortOrder, bool IsVisible, int ArticleCount, int PublishedCount);

public sealed class BlogCategoryService(ApplicationDbContext db, BlogMediaStorage media, TimeProvider clock, IMemoryCache cache)
{
    internal const string PublicCategoriesKey = "blog:categories";

    public async Task<IReadOnlyDictionary<string, int>> PublicCountsAsync(CancellationToken token) =>
        (await cache.GetOrCreateAsync(PublicCategoriesKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            var now = clock.GetUtcNow();
            return await db.BlogCategories.AsNoTracking().Where(category => category.IsVisible)
                .Select(category => new
                {
                    category.Slug,
                    Count = db.RelaxArticles.Count(article => article.BlogCategoryId == category.Id &&
                        article.Status == BlogArticleState.Published && article.PublishedAt <= now && article.TrashedAt == null)
                }).Where(category => category.Count > 0)
                .ToDictionaryAsync(category => category.Slug, category => category.Count, token);
        }))!;
    public async Task<IReadOnlyList<BlogCategoryRow>> ListAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow();
        return await db.BlogCategories.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new BlogCategoryRow(x.Id, x.Name, x.Slug, x.Description, x.ColorKey, x.CoverImagePath,
                x.SortOrder, x.IsVisible,
                db.RelaxArticles.Count(a => a.BlogCategoryId == x.Id),
                db.RelaxArticles.Count(a => a.BlogCategoryId == x.Id && a.Status == BlogArticleState.Published && a.PublishedAt <= now)))
            .ToListAsync(token);
    }

    public async Task<BlogCategory> SaveAsync(int? id, BlogCategoryInput input, CancellationToken token)
    {
        var name = BlogInput.Text(input.Name, 100, "Tên danh mục");
        if (name.Length == 0) throw BlogRequestException.Invalid("Hãy nhập tên danh mục.");
        var slug = BlogInput.Text(input.Slug, 120, "Đường dẫn");
        if (slug.Length == 0) slug = BlogSlug.FromTitle(name, 120);
        if (!BlogSlug.IsValid(slug, 120)) throw BlogRequestException.Invalid("Đường dẫn chỉ dùng chữ thường, số và dấu gạch ngang.");
        var color = input.ColorKey ?? "sand";
        if (!BlogCategory.Colors.Contains(color)) throw BlogRequestException.Invalid("Màu nhãn không hợp lệ.");
        var cover = BlogInput.Optional(BlogInput.Text(input.CoverImagePath, 300, "Đường dẫn ảnh"));
        if (cover is not null && !media.Exists(cover)) throw BlogRequestException.Invalid("Ảnh danh mục không còn trong thư viện.");
        var description = BlogInput.Optional(BlogInput.Text(input.Description, 300, "Mô tả"));
        var now = clock.GetUtcNow();
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        if (await db.BlogCategories.AnyAsync(x => x.Id != id && (x.Slug == slug || x.Name == name), token))
            throw BlogRequestException.Invalid("Tên hoặc đường dẫn danh mục đã được dùng.");
        var category = id is int key
            ? await db.BlogCategories.SingleOrDefaultAsync(x => x.Id == key, token) ?? throw BlogRequestException.Missing("Không tìm thấy danh mục.")
            : new BlogCategory { CreatedAt = now, SortOrder = 1 + (await db.BlogCategories.MaxAsync(x => (int?)x.SortOrder, token) ?? -1) };
        if (id is null) db.BlogCategories.Add(category);
        if (id is not null && category.Name != name)
            await db.RelaxArticles.Where(a => a.BlogCategoryId == id).ExecuteUpdateAsync(t => t.SetProperty(a => a.Category, name), token);
        category.Name = name;
        category.Slug = slug;
        category.Description = description;
        category.ColorKey = color;
        category.CoverImagePath = cover;
        category.IsVisible = input.IsVisible;
        category.UpdatedAt = now;
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
        return category;
    }

    public async Task ReorderAsync(int[]? ids, CancellationToken token)
    {
        var order = BlogInput.Ids(ids, 1000);
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var categories = await db.BlogCategories.ToDictionaryAsync(x => x.Id, token);
        if (order.Length != categories.Count || order.Any(id => !categories.ContainsKey(id)))
            throw BlogRequestException.Conflict("Danh mục đã thay đổi. Hãy tải lại danh sách.");
        var now = clock.GetUtcNow();
        for (var index = 0; index < order.Length; index++)
        {
            var category = categories[order[index]];
            if (category.SortOrder == index) continue;
            category.SortOrder = index;
            category.UpdatedAt = now;
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
    }

    public async Task RemoveAsync(int id, int? moveTo, CancellationToken token)
    {
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var category = await db.BlogCategories.SingleOrDefaultAsync(x => x.Id == id, token)
            ?? throw BlogRequestException.Missing("Không tìm thấy danh mục.");
        if (await db.BlogCategories.CountAsync(token) <= 1)
            throw BlogRequestException.Invalid("Cần giữ lại ít nhất một danh mục.");
        var articles = db.RelaxArticles.Where(x => x.BlogCategoryId == id);
        if (await articles.AnyAsync(token))
        {
            var destination = moveTo is not null && moveTo != id
                ? await db.BlogCategories.SingleOrDefaultAsync(x => x.Id == moveTo, token)
                : null;
            if (destination is null) throw BlogRequestException.Invalid("Hãy chọn danh mục nhận các bài viết.");
            await articles.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.BlogCategoryId, destination.Id)
                .SetProperty(x => x.Category, destination.Name), token);
        }
        await db.Database.ExecuteSqlInterpolatedAsync($$"""
            UPDATE "RelaxArticles"
            SET "WorkingDraftJson" = jsonb_set("WorkingDraftJson"::jsonb, '{categoryId}',
                COALESCE(to_jsonb(CAST({{moveTo}} AS integer)), 'null'::jsonb))::text
            WHERE "WorkingDraftJson"::jsonb ->> 'categoryId' = CAST({{id}} AS text);
            """, token);
        db.BlogCategories.Remove(category);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
    }
}
