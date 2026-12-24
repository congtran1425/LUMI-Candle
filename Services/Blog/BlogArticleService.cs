using System.Text.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Database.Blog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LUMI_Candle.Services.Blog;

public sealed class BlogArticleService(ApplicationDbContext db, BlogMediaStorage media, TimeProvider clock, IMemoryCache cache, ICustomerCatalogService catalog)
{
    private const int PageSize = 20;
    private static readonly string[] ReservedSlugs = ["articles", "new", "categories", "comments", "preview"];

    public IQueryable<RelaxArticleEntry> PublicArticles(DateTimeOffset now) => db.RelaxArticles.AsNoTracking()
        .Where(article => article.Status == BlogArticleState.Published && article.PublishedAt <= now);

    public async Task<object> ListAsync(string? status, int? categoryId, string? q, string? sort, int page, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var search = BlogInput.Text(q, 200, "Tìm kiếm");
        var candidates = db.RelaxArticles.AsNoTracking();
        var totals = await candidates.GroupBy(_ => 1).Select(g => new
        {
            all = g.Count(x => x.Status != BlogArticleState.Trashed),
            draft = g.Count(x => x.Status == BlogArticleState.Draft),
            published = g.Count(x => x.PublishedAt <= now && x.Status == BlogArticleState.Published),
            scheduled = g.Count(x => x.PublishedAt > now && x.Status == BlogArticleState.Published),
            trashed = g.Count(x => x.Status == BlogArticleState.Trashed)
        }).SingleOrDefaultAsync(token);

        var cutoff = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(-29));
        var views30 = await db.BlogArticleViews.Where(v => v.Day >= cutoff).SumAsync(v => (long?)v.Count, token) ?? 0;
        var pending = await db.BlogComments.CountAsync(c => c.Status == BlogCommentState.Pending &&
            c.Article.Status != BlogArticleState.Trashed, token);
        var filtered = status switch
        {
            null or "" or "all" => candidates.Where(x => x.Status != BlogArticleState.Trashed),
            "draft" => candidates.Where(x => x.Status == BlogArticleState.Draft),
            "published" => candidates.Where(x => x.Status == BlogArticleState.Published && x.PublishedAt <= now),
            "scheduled" => candidates.Where(x => x.Status == BlogArticleState.Published && x.PublishedAt > now),
            "trashed" => candidates.Where(x => x.Status == BlogArticleState.Trashed),
            _ => throw BlogRequestException.Invalid("Trạng thái bài viết không hợp lệ.")
        };
        if (categoryId.HasValue) filtered = filtered.Where(x => x.BlogCategoryId == categoryId);
        if (search.Length > 0) filtered = filtered.Where(x => x.Title.Contains(search) || x.Excerpt.Contains(search));
        var count = await filtered.CountAsync(token);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(count / (double)PageSize)));
        var rows = filtered.Select(article => new
        {
            article.Id, article.Title, article.Slug, article.Excerpt, article.CoverPath, article.AuthorName,
            article.BlogCategoryId, category = article.BlogCategory == null ? article.Category : article.BlogCategory.Name,
            color = article.BlogCategory == null ? "sand" : article.BlogCategory.ColorKey,
            article.IsFeatured, article.PublishedAt, article.UpdatedAt, article.RowVersion,
            state = article.Status == BlogArticleState.Trashed ? "trashed" :
                article.PublishedAt == null ? "draft" : article.PublishedAt > now ? "scheduled" : "published",
            views = db.BlogArticleViews.Where(v => v.ArticleId == article.Id).Sum(v => (long?)v.Count) ?? 0,
            comments = db.BlogComments.Count(c => c.ArticleId == article.Id),
            pending = db.BlogComments.Count(c => c.ArticleId == article.Id && c.Status == BlogCommentState.Pending)
        });
        var ordered = sort switch
        {
            null or "" or "updated" => rows.OrderByDescending(x => x.UpdatedAt),
            "published" => rows.OrderByDescending(x => x.PublishedAt),
            "popular" => rows.OrderByDescending(x => x.views),
            _ => throw BlogRequestException.Invalid("Thứ tự sắp xếp không hợp lệ.")
        };
        return new
        {
            stats = new { total = totals?.all ?? 0, published = totals?.published ?? 0, views30, pending },
            counts = new { all = totals?.all ?? 0, draft = totals?.draft ?? 0, published = totals?.published ?? 0,
                scheduled = totals?.scheduled ?? 0, trashed = totals?.trashed ?? 0 },
            count, page, pageSize = PageSize,
            rows = await ordered.ThenByDescending(x => x.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(token)
        };
    }

    public async Task<object> GetAsync(int id, CancellationToken token)
    {
        var article = await db.RelaxArticles.AsNoTracking().Include(x => x.RelatedProducts).SingleOrDefaultAsync(x => x.Id == id, token)
            ?? throw BlogRequestException.Missing("Không tìm thấy bài viết.");
        var draft = article.WorkingDraftJson is null ? null
            : JsonSerializer.Deserialize<BlogArticleInput>(article.WorkingDraftJson, BlogContentValidator.Json);
        var input = draft ?? InputFrom(article);
        var ids = (input.Products ?? []).Select(p => p.ProductId).Concat(ProductIds(input.Content)).Distinct().ToArray();
        var products = await QueryProducts(db.Products.AsNoTracking().Where(product => ids.Contains(product.ProductId))).ToListAsync(token);
        return new
        {
            article.Id,
            input = input with { RowVersion = Convert.ToBase64String(article.RowVersion) },
            status = State(article, clock.GetUtcNow()), article.PublishedAt, article.UpdatedAt,
            hasWorkingDraft = draft is not null, products
        };
    }

    public async Task<int> SaveAsync(int? id, BlogArticleInput input, string? userId, CancellationToken token)
    {
        var publish = !input.Autosave && input.Status is "published" or "scheduled";
        var content = BlogContentValidator.Validate(input.Content, media.Exists, publish);
        var now = clock.GetUtcNow();
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var article = id is int key ? await TrackedAsync(key, token) :
            new RelaxArticleEntry { CreatedAt = now, AuthorUserId = userId };
        if (article.TrashedAt != null) throw BlogRequestException.Invalid("Hãy khôi phục bài viết trước khi chỉnh sửa.");
        if (id != null) RequireVersion(article, input.RowVersion);

        var stage = input.Autosave && article.PublishedAt != null;
        if (!input.Autosave && input.Status is not (null or "draft" or "published" or "scheduled"))
            throw BlogRequestException.Invalid("Trạng thái bài viết không hợp lệ.");
        var title = BlogInput.Text(input.Title, RelaxArticleEntry.TitleLimit, "Tiêu đề");
        var slug = BlogInput.Text(input.Slug, RelaxArticleEntry.SlugLimit, "Đường dẫn");
        var excerpt = BlogInput.Text(input.Excerpt, RelaxArticleEntry.ExcerptLimit, "Tóm tắt");
        var cover = BlogInput.Text(input.CoverImagePath, RelaxArticleEntry.CoverLimit, "Ảnh bìa");
        var coverAlt = BlogInput.Optional(BlogInput.Text(input.CoverAlt, 250, "Mô tả ảnh bìa"));
        var author = BlogInput.Optional(BlogInput.Text(input.AuthorName, 100, "Tác giả")) ?? "Đội ngũ Lumi";
        var seoTitle = BlogInput.Optional(BlogInput.Text(input.SeoTitle, 70, "Tiêu đề SEO"));
        var seoDescription = BlogInput.Optional(BlogInput.Text(input.SeoDescription, 170, "Mô tả SEO"));
        if (title.Length == 0 && !input.Autosave) throw BlogRequestException.Invalid("Hãy nhập tiêu đề bài viết.");
        if (cover.Length != 0 && !media.Exists(cover)) throw BlogRequestException.Invalid("Ảnh bìa không còn trong thư viện.");
        var category = input.CategoryId.HasValue ? await db.BlogCategories.FindAsync([input.CategoryId.Value], token) : null;
        if (input.CategoryId.HasValue && category is null) throw BlogRequestException.Invalid("Danh mục đã thay đổi. Hãy chọn lại.");

        if (publish)
        {
            if (category is null || cover.Length == 0 || coverAlt is null)
                throw BlogRequestException.Invalid("Trước khi xuất bản, hãy chọn danh mục, ảnh bìa và nhập mô tả ảnh bìa.");
            EnsureContent(content);
        }
        var productChoices = await ValidateProductsAsync(input.Products, content.Blocks, token);
        slug = await ChooseSlugAsync(slug, title, article.Id, input.Autosave, token);
        DateTimeOffset? publishedAt = publish ? input.PublishedAt?.ToUniversalTime() ?? article.PublishedAt ?? now : null;
        if (!input.Autosave && input.Status == "scheduled" && publishedAt <= now)
            throw BlogRequestException.Invalid("Giờ lên lịch phải sau thời điểm hiện tại.");

        if (stage)
        {
            article.WorkingDraftJson = JsonSerializer.Serialize(input with
            {
                Title = title, Slug = slug, Excerpt = excerpt, CoverImagePath = cover, CoverAlt = coverAlt,
                AuthorName = author, SeoTitle = seoTitle, SeoDescription = seoDescription,
                Content = content.Blocks.ToArray(), Products = productChoices, RowVersion = null
            }, BlogContentValidator.Json);
        }
        else
        {
            if (article.Id != 0) await SaveSlugAliasAsync(article, slug, token);
            article.Title = title.Length == 0 ? "Bài chưa có tiêu đề" : title;
            article.Slug = slug;
            article.Excerpt = excerpt;
            article.CoverPath = cover;
            article.CoverAlt = coverAlt;
            article.BlogCategoryId = category?.Id;
            article.Category = category?.Name ?? "";
            article.AuthorName = author;
            article.SeoTitle = seoTitle;
            article.SeoDescription = seoDescription;
            article.PublishedAt = publishedAt;
            article.ShowToc = input.ShowToc;
            article.AllowComments = input.AllowComments;
            article.Body = content.Text;
            article.ContentJson = JsonSerializer.Serialize(content.Blocks, BlogContentValidator.Json);
            article.HeadingsJson = JsonSerializer.Serialize(content.Headings, BlogContentValidator.Json);
            article.WordCount = content.WordCount;
            article.ReadMinutes = content.ReadMinutes;
            article.WorkingDraftJson = null;
            await SetFeaturedAsync(article, input.Autosave ? article.IsFeatured : input.IsFeatured, token);
            if (id is null) db.RelaxArticles.Add(article);
            SetRelatedProducts(article, productChoices);
        }

        article.UpdatedAt = now;
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
        return article.Id;
    }

    public async Task<bool> SlugAvailableAsync(string? slug, int? excludeId, CancellationToken token) =>
        BlogSlug.IsValid(slug) && !ReservedSlugs.Contains(slug) &&
        !await db.RelaxArticles.AnyAsync(x => x.Slug == slug && x.Id != excludeId, token) &&
        !await db.BlogArticleSlugAliases.AnyAsync(x => x.Slug == slug && x.ArticleId != excludeId, token);

    public async Task QuickEditAsync(int id, BlogQuickEditInput input, CancellationToken token)
    {
        var title = BlogInput.Text(input.Title, RelaxArticleEntry.TitleLimit, "Tiêu đề");
        var author = BlogInput.Optional(BlogInput.Text(input.AuthorName, 100, "Tác giả")) ?? "Đội ngũ Lumi";
        var requested = BlogInput.Text(input.Slug, RelaxArticleEntry.SlugLimit, "Đường dẫn");
        if (title.Length == 0) throw BlogRequestException.Invalid("Hãy nhập tiêu đề bài viết.");

        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var article = await TrackedAsync(id, token);
        if (article.TrashedAt is not null) throw BlogRequestException.Invalid("Hãy khôi phục bài trước khi sửa.");
        RequireVersion(article, input.RowVersion);

        var category = input.CategoryId is int categoryId ? await db.BlogCategories.FindAsync([categoryId], token) : null;
        if (category is null && (input.CategoryId is not null || article.PublishedAt is not null))
            throw BlogRequestException.Invalid("Hãy chọn danh mục bài viết.");
        var slug = await ChooseSlugAsync(requested, title, id, false, token);
        await SaveSlugAliasAsync(article, slug, token);

        // Keep edits the writer made in the working draft. Carry over only fields
        // that still match the saved article.
        if (article.WorkingDraftJson is { } json &&
            JsonSerializer.Deserialize<BlogArticleInput>(json, BlogContentValidator.Json) is { } working)
        {
            article.WorkingDraftJson = JsonSerializer.Serialize(working with
            {
                Title = working.Title == article.Title ? title : working.Title,
                Slug = working.Slug == article.Slug ? slug : working.Slug,
                CategoryId = working.CategoryId == article.BlogCategoryId ? category?.Id : working.CategoryId,
                AuthorName = working.AuthorName == article.AuthorName ? author : working.AuthorName
            }, BlogContentValidator.Json);
        }

        article.Title = title;
        article.Slug = slug;
        article.BlogCategoryId = category?.Id;
        article.Category = category?.Name ?? "";
        article.AuthorName = author;
        article.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
    }

    public async Task ChangeStatusAsync(int id, BlogArticleStatusInput input, CancellationToken token)
    {
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var article = await TrackedAsync(id, token);
        RequireVersion(article, input.RowVersion);
        ApplyState(article, input.Status, input.PublishedAt?.ToUniversalTime(), clock.GetUtcNow());
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
    }

    public async Task BulkAsync(BlogBulkInput input, CancellationToken token)
    {
        var ids = BlogInput.Ids(input.Ids);
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var articles = await db.RelaxArticles.Where(x => ids.Contains(x.Id)).ToListAsync(token);
        if (articles.Count != ids.Length) throw BlogRequestException.Conflict("Danh sách bài đã thay đổi.");
        BlogCategory? category = null;
        if (input.Action == "category")
            category = await db.BlogCategories.SingleOrDefaultAsync(x => x.Id == input.CategoryId, token)
                ?? throw BlogRequestException.Invalid("Hãy chọn danh mục.");
        var now = clock.GetUtcNow();
        foreach (var article in articles)
        {
            if (category is not null)
            {
                article.BlogCategoryId = category.Id;
                article.Category = category.Name;
                article.UpdatedAt = now;
                continue;
            }
            ApplyState(article, input.Action, null, now);
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
    }

    public async Task<int> DuplicateAsync(int id, string? userId, CancellationToken token)
    {
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var source = await TrackedAsync(id, token);
        var now = clock.GetUtcNow();
        var title = $"{source.Title[..Math.Min(source.Title.Length, RelaxArticleEntry.TitleLimit - 11)]} (Bản sao)";
        var article = new RelaxArticleEntry
        {
            Title = title, Slug = await ChooseSlugAsync("", title, 0, true, token),
            Excerpt = source.Excerpt, CoverPath = source.CoverPath, CoverAlt = source.CoverAlt,
            Category = source.Category, BlogCategoryId = source.BlogCategoryId,
            ShowToc = source.ShowToc, AllowComments = source.AllowComments, AuthorName = source.AuthorName, AuthorUserId = userId,
            CreatedAt = now, UpdatedAt = now, ContentJson = source.ContentJson, HeadingsJson = source.HeadingsJson,
            WordCount = source.WordCount, ReadMinutes = source.ReadMinutes, Body = source.Body,
            SeoTitle = source.SeoTitle, SeoDescription = source.SeoDescription
        };
        db.RelaxArticles.Add(article);
        SetRelatedProducts(article, source.RelatedProducts.OrderBy(x => x.SortOrder)
            .Select(x => new BlogProductInput(x.ProductId, x.IsMentioned)).ToArray());
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
        return article.Id;
    }

    public async Task DeleteAsync(int id, CancellationToken token)
    {
        await using var transaction = await BlogTransaction.BeginAsync(db, "LumiBlogArticles", token);
        var article = await TrackedAsync(id, token);
        if (article.TrashedAt is null) throw BlogRequestException.Invalid("Hãy đưa bài viết vào thùng rác trước.");
        db.RelaxArticles.Remove(article);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        cache.Remove(BlogCategoryService.PublicCategoriesKey);
    }

    public async Task<IReadOnlyList<BlogProductChoice>> SearchProductsAsync(string? q, CancellationToken token)
    {
        var search = BlogInput.Text(q, 120, "Tìm sản phẩm");
        var matches = db.Products.AsNoTracking().Where(p => p.IsActive &&
                (PostgresDatabase.Fold(EF.Functions.Collate(p.Name, "C")).Contains(PostgresDatabase.Fold(search)) ||
                 PostgresDatabase.Fold(EF.Functions.Collate(p.SKU, "C")).Contains(PostgresDatabase.Fold(search))))
            .OrderBy(p => p.Name).ThenBy(p => p.ProductId).Take(20);
        return await QueryProducts(matches).ToListAsync(token);
    }

    public async Task<IReadOnlyList<BlogProductChoice>> SuggestProductsAsync(int[]? ids, CancellationToken token)
    {
        var mentioned = (ids ?? []).Where(id => id > 0).Distinct().Take(4).ToArray();
        var available = db.Products.AsNoTracking().Where(p => p.IsActive && p.Variants.Any(v => v.IsActive));
        var inline = await QueryProducts(available.Where(p => mentioned.Contains(p.ProductId))).ToListAsync(token);
        var groups = inline.Select(p => p.ScentGroupId).Distinct().ToArray();
        var extras = await QueryProducts(available.OrderByDescending(p => groups.Contains(p.ScentGroupId))
            .ThenByDescending(p => db.OrderItems.Where(i => i.Variant.ProductId == p.ProductId && i.Order.Status == OrderStatuses.Completed)
                .Sum(i => (int?)i.Quantity) ?? 0).ThenBy(p => p.ProductId)
            .Where(p => !mentioned.Contains(p.ProductId)).Take(4 - inline.Count)).ToListAsync(token);
        var suggestions = inline.OrderBy(p => Array.IndexOf(mentioned, p.ProductId)).Concat(extras).ToArray();
        var live = (await catalog.GetActiveProductsAsync(suggestions.Select(row => row.ProductId).ToArray(), token))
            .ToDictionary(product => product.Id);
        return suggestions.Where(row => live.ContainsKey(row.ProductId)).Select(row =>
        {
            var product = live[row.ProductId];
            return row with { Price = product.BasePrice, OriginalPrice = product.StartingVariant.OriginalPrice };
        }).ToArray();
    }

    public static IQueryable<BlogProductChoice> QueryProducts(IQueryable<Product> products) =>
        products.Select(p => new BlogProductChoice(p.ProductId, p.SKU, p.Name,
            p.Variants.Where(v => v.IsActive).Min(v => (decimal?)v.Price),
            p.Variants.Where(v => v.IsActive).Sum(v => v.Stock), p.ImagePath, p.ScentGroupId));

    private static BlogArticleInput InputFrom(RelaxArticleEntry article) => new(
        article.Title, article.Slug, article.Excerpt, article.CoverPath, article.BlogCategoryId,
        BlogContentValidator.ReadBlocks(article.ContentJson, article.Body).ToArray(),
        article.RelatedProducts.OrderBy(x => x.SortOrder).Select(x => new BlogProductInput(x.ProductId, x.IsMentioned)).ToArray(),
        article.ShowToc, article.IsFeatured, article.AllowComments, article.AuthorName, article.SeoTitle,
        article.SeoDescription, PublishedAt: article.PublishedAt, CoverAlt: article.CoverAlt);

    private async Task<RelaxArticleEntry> TrackedAsync(int id, CancellationToken token) =>
        await db.RelaxArticles.Include(x => x.RelatedProducts).SingleOrDefaultAsync(x => x.Id == id, token)
            ?? throw BlogRequestException.Missing("Không tìm thấy bài viết.");

    private static string State(RelaxArticleEntry article, DateTimeOffset now) =>
        article.TrashedAt != null ? "trashed" : article.PublishedAt == null ? "draft" :
        article.PublishedAt > now ? "scheduled" : "published";

    private void ApplyState(RelaxArticleEntry article, string? status, DateTimeOffset? date, DateTimeOffset now)
    {
        switch (status)
        {
            case "published":
            case "scheduled":
                if (article.TrashedAt != null) throw BlogRequestException.Invalid("Hãy khôi phục bài viết trước khi xuất bản.");
                if (article.BlogCategoryId is null || !media.Exists(article.CoverPath) || string.IsNullOrWhiteSpace(article.CoverAlt))
                    throw BlogRequestException.Invalid($"Bài «{article.Title}» cần danh mục, ảnh bìa và mô tả ảnh.");
                EnsureContent(BlogContentValidator.Validate(BlogContentValidator.ReadBlocks(article.ContentJson, article.Body), media.Exists, true));
                if (status == "scheduled" && (date is null || date <= now))
                    throw BlogRequestException.Invalid("Giờ lên lịch phải sau thời điểm hiện tại.");
                article.PublishedAt = date ?? (article.PublishedAt <= now ? article.PublishedAt : now);
                break;
            case "trashed":
                article.TrashedAt ??= now;
                article.PublishedAt = null;
                article.IsFeatured = false;
                break;
            case "draft":
            case "restore":
                article.TrashedAt = null;
                article.PublishedAt = null;
                break;
            default:
                throw BlogRequestException.Invalid("Thao tác bài viết không hợp lệ.");
        }
        article.UpdatedAt = now;
    }

    private static void EnsureContent(BlogContent content)
    {
        if (content.WordCount == 0 && content.Blocks.All(block => block.Type is "paragraph" or "divider"))
            throw BlogRequestException.Invalid("Hãy thêm ít nhất một khối có nội dung trước khi xuất bản.");
    }

    private async Task<string> ChooseSlugAsync(string requested, string title, int id, bool autosave, CancellationToken token)
    {
        if (requested != "" && await SlugAvailableAsync(requested, id, token)) return requested;
        if (requested != "" && !autosave)
            throw BlogRequestException.Invalid("Đường dẫn đã được dùng hoặc không hợp lệ. Chỉ dùng chữ thường, số và dấu gạch ngang.");
        var seed = BlogSlug.FromTitle(title);
        if (seed.Length == 0) seed = "bai-viet";
        var slug = seed;
        for (var suffix = 2; !await SlugAvailableAsync(slug, id, token); suffix++)
            slug = BlogSlug.WithSuffix(seed, suffix, RelaxArticleEntry.SlugLimit);
        return slug;
    }

    private async Task SaveSlugAliasAsync(RelaxArticleEntry article, string slug, CancellationToken token)
    {
        if (article.Slug == slug) return;
        var alias = await db.BlogArticleSlugAliases.FindAsync([slug], token);
        if (alias is not null) db.BlogArticleSlugAliases.Remove(alias);
        db.BlogArticleSlugAliases.Add(new BlogArticleSlugAlias { ArticleId = article.Id, Slug = article.Slug });
    }

    private async Task SetFeaturedAsync(RelaxArticleEntry article, bool featured, CancellationToken token)
    {
        if (featured)
            await db.RelaxArticles.Where(x => x.Id != article.Id && x.IsFeatured)
                .ExecuteUpdateAsync(x => x.SetProperty(a => a.IsFeatured, false), token);
        article.IsFeatured = featured;
    }

    private static void RequireVersion(RelaxArticleEntry article, string? expected)
    {
        if (expected is null || expected != Convert.ToBase64String(article.RowVersion))
            throw BlogRequestException.Conflict("Bài đã được sửa ở nơi khác. Hãy tải lại trang.");
    }

    public static int[] ProductIds(IReadOnlyList<BlogBlock>? blocks) => (blocks ?? [])
        .Where(block => block.Type == "product").Select(block => block.Data.GetProperty("productId").GetInt32())
        .Where(id => id > 0).Distinct().ToArray();

    private async Task<BlogProductInput[]> ValidateProductsAsync(BlogProductInput[]? products, IReadOnlyList<BlogBlock> blocks, CancellationToken token)
    {
        var choices = products ?? [];
        if (choices.Length > 4 || choices.Any(x => x is null || x.ProductId <= 0) ||
            choices.Select(x => x.ProductId).Distinct().Count() != choices.Length)
            throw BlogRequestException.Invalid("Chọn tối đa bốn sản phẩm gợi ý khác nhau.");
        var ids = choices.Select(x => x.ProductId).Concat(ProductIds(blocks)).Distinct().ToArray();
        if (ids.Length > 0 && await db.Products.CountAsync(x => ids.Contains(x.ProductId), token) != ids.Length)
            throw BlogRequestException.Invalid("Một sản phẩm đã thay đổi. Hãy chọn lại.");
        return choices;
    }

    private void SetRelatedProducts(RelaxArticleEntry article, BlogProductInput[] choices)
    {
        var saved = article.RelatedProducts.ToDictionary(x => x.ProductId);
        var wanted = choices.Select(x => x.ProductId).ToHashSet();
        db.BlogArticleProducts.RemoveRange(saved.Values.Where(x => !wanted.Contains(x.ProductId)));
        for (var index = 0; index < choices.Length; index++)
        {
            var choice = choices[index];
            if (!saved.TryGetValue(choice.ProductId, out var record))
            {
                record = new BlogArticleProduct { Article = article, ProductId = choice.ProductId };
                article.RelatedProducts.Add(record);
            }
            record.SortOrder = index;
            record.IsMentioned = choice.IsMentioned;
        }
    }
}
