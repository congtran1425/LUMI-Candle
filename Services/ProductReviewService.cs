using System.Globalization;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed class ProductReviewService(ApplicationDbContext db, ReviewImageStore images, TimeProvider clock,
    ILogger<ProductReviewService> logger)
{
    private IQueryable<ProductReview> Active => db.ProductReviews.Where(review => review.DeletedAt == null);

    public async Task<ProductReviewStats> GetStatsAsync(int productId, CancellationToken ct = default)
    {
        var grouped = await Active.Where(review => review.ProductId == productId)
            .GroupBy(review => review.Rating)
            .Select(group => new
            {
                Rating = group.Key, Count = group.Count(),
                Images = group.Count(review => review.ImagePaths != null),
                Unanswered = group.Count(review => review.AdminReply == null)
            }).ToListAsync(ct);
        var byRating = Enumerable.Range(1, 5).ToDictionary(rating => rating, rating =>
            grouped.FirstOrDefault(group => group.Rating == rating)?.Count ?? 0);
        var count = grouped.Sum(group => group.Count);
        var average = count == 0 ? 0m : grouped.Sum(group => (decimal)group.Rating * group.Count) / count;
        var sold = await CompletedItems(productId).SumAsync(item => (long)item.Quantity, ct);
        return new ProductReviewStats(count, average, byRating, grouped.Sum(group => group.Images),
            grouped.Sum(group => group.Unanswered), sold);
    }

    public async Task<ProductReviewPage> GetPublicAsync(int productId, string? customerUserId, int? rating,
        bool withImages, string? sort, int page, CancellationToken ct = default)
    {
        var query = FilterRating(Active.Where(review => review.ProductId == productId), rating);
        if (withImages)
            query = query.Where(review => review.ImagePaths != null);

        var result = await ReadPageAsync(productId, query, sort, page, 5, customerUserId, admin: false, ct);
        if (customerUserId is null)
            return result;

        var purchases = CompletedItems(productId).Where(item => item.Order.CustomerUserId == customerUserId);
        var eligible = await purchases
            .Where(item => !db.ProductReviews.Any(review => review.OrderItemId == item.OrderItemId))
            .OrderByDescending(item => item.Order.OrderDate).ThenByDescending(item => item.OrderItemId)
            .Select(item => new ProductReviewPurchase(item.OrderItemId, item.Order.OrderCode, item.VariantNameSnapshot))
            .ToArrayAsync(ct);
        return result with
        {
            EligibleItems = eligible,
            HasCompletedPurchase = eligible.Length > 0 || await purchases.AnyAsync(ct)
        };
    }

    public Task<ProductReviewPage> GetAdminAsync(int productId, string? query, string? replyFilter,
        int? rating, string? sort, int page, CancellationToken ct = default)
    {
        var reviews = FilterRating(Active.Where(review => review.ProductId == productId), rating);
        if (replyFilter == "chua")
            reviews = reviews.Where(review => review.AdminReply == null);
        if (replyFilter == "da")
            reviews = reviews.Where(review => review.AdminReply != null);

        var search = query?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            search = search[..Math.Min(150, search.Length)];
            reviews = reviews.Where(review =>
                EF.Functions.Collate(review.ReviewerName, "Latin1_General_100_CI_AI").Contains(search) ||
                EF.Functions.Collate(review.Comment, "Latin1_General_100_CI_AI").Contains(search) ||
                review.OrderItem.Order.OrderCode.Contains(search));
        }
        return ReadPageAsync(productId, reviews, sort, page, 10, null, admin: true, ct);
    }

    public async Task<IReadOnlyDictionary<int, int>> GetUnansweredCountsAsync(IReadOnlyCollection<int> productIds,
        CancellationToken ct = default) =>
        await Active.Where(review => review.AdminReply == null && productIds.Contains(review.ProductId))
            .GroupBy(review => review.ProductId)
            .ToDictionaryAsync(group => group.Key, group => group.Count(), ct);

    private async Task<ProductReviewPage> ReadPageAsync(int productId, IQueryable<ProductReview> query, string? sort,
        int page, int pageSize, string? customerUserId, bool admin, CancellationToken ct)
    {
        var stats = await GetStatsAsync(productId, ct);
        var count = await query.CountAsync(ct);
        var pageCount = Math.Max(1, (int)Math.Ceiling((decimal)count / pageSize));
        page = Math.Clamp(page, 1, pageCount);
        var ordered = sort switch
        {
            "cu-nhat" when admin => query.OrderBy(review => review.CreatedAt),
            "diem-cao-nhat" or "diem-cao" when !admin => query.OrderByDescending(review => review.Rating).ThenByDescending(review => review.CreatedAt),
            "diem-thap-nhat" or "diem-thap" => query.OrderBy(review => review.Rating).ThenByDescending(review => review.CreatedAt),
            "huu-ich-nhat" or "huu-ich" when !admin => query.OrderByDescending(review => review.HelpfulCount).ThenByDescending(review => review.CreatedAt),
            _ => query.OrderByDescending(review => review.CreatedAt)
        };
        var rows = await ordered.ThenByDescending(review => review.ProductReviewId).AsNoTracking()
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(review => new
            {
                review.ProductReviewId, review.ReviewerName, review.VariantNameSnapshot, review.Rating,
                review.Comment, review.ImagePaths, review.HelpfulCount, review.AdminReply, review.AdminRepliedAt, review.CreatedAt,
                IsOwn = customerUserId != null && review.CustomerUserId == customerUserId,
                Liked = customerUserId != null && review.Votes.Any(vote => vote.CustomerUserId == customerUserId),
                OrderCode = admin ? review.OrderItem.Order.OrderCode : null
            }).ToListAsync(ct);
        var entries = rows.Select(row => new ProductReviewEntry(row.ProductReviewId,
            admin ? row.ReviewerName : MaskName(row.ReviewerName), row.VariantNameSnapshot, row.Rating, row.Comment,
            ReviewImageStore.Paths(row.ImagePaths), row.HelpfulCount, row.Liked, row.IsOwn, row.AdminReply,
            row.AdminRepliedAt, row.CreatedAt, row.OrderCode)).ToArray();
        return new ProductReviewPage(stats, entries, page, pageCount, count, [], false);
    }

    public async Task CreateAsync(int productId, int orderItemId, string customerUserId, int rating,
        string? comment, IReadOnlyList<IFormFile> uploads, CancellationToken ct = default)
    {
        var content = comment?.Trim() ?? string.Empty;
        if (rating is < 1 or > 5) throw new ProductReviewException("Hãy chọn từ 1 đến 5 sao.");
        if (content.Length is < 10 or > 1000) throw new ProductReviewException("Đánh giá cần từ 10 đến 1.000 ký tự.");
        if (uploads.Count > 3) throw new ProductReviewException("Bạn có thể tải tối đa 3 ảnh.");

        var item = await CompletedItems(productId).AsNoTracking()
            .Where(item => item.OrderItemId == orderItemId && item.Order.CustomerUserId == customerUserId &&
                item.Variant.Product.IsActive)
            .Select(item => new { item.VariantNameSnapshot }).SingleOrDefaultAsync(ct);
        if (item is null) throw new ProductReviewException("Bạn chỉ có thể đánh giá sản phẩm trong đơn đã hoàn thành của mình.");
        if (await db.ProductReviews.AnyAsync(review => review.OrderItemId == orderItemId, ct))
            throw new ProductReviewException("Bạn đã đánh giá sản phẩm trong lần mua này.");

        var displayName = await db.Users.Where(user => user.Id == customerUserId).Select(user => user.DisplayName).SingleOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(displayName)) throw new ProductReviewException("Hãy cập nhật tên hiển thị để gửi đánh giá.");
        var paths = new List<string>(uploads.Count);
        try
        {
            foreach (var file in uploads)
                paths.Add(await images.SaveAsync(file, ct));

            db.ProductReviews.Add(new ProductReview
            {
                ProductId = productId, OrderItemId = orderItemId, CustomerUserId = customerUserId,
                ReviewerName = TruncateName(displayName),
                VariantNameSnapshot = item.VariantNameSnapshot, Rating = (byte)rating, Comment = content,
                ImagePaths = paths.Count == 0 ? null : string.Join('\n', paths), CreatedAt = clock.GetUtcNow().UtcDateTime
            });
            await db.SaveChangesAsync(ct);
        }
        catch (ArgumentException exception)
        {
            CleanFiles(paths);
            throw new ProductReviewException(exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CleanFiles(paths);
            logger.LogWarning(exception, "Could not save a product review image.");
            throw new ProductReviewException("Chưa lưu được ảnh đánh giá. Bạn hãy thử lại.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            CleanFiles(paths);
            throw new ProductReviewException("Bạn đã đánh giá sản phẩm trong lần mua này.");
        }
        catch
        {
            CleanFiles(paths);
            throw;
        }
    }

    public async Task<int> ToggleHelpfulAsync(int reviewId, string customerUserId, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var target = Active.Where(review => review.ProductReviewId == reviewId);
        // Serialize both toggles and deletion by taking a write lock on the review before touching votes.
        if (await target.ExecuteUpdateAsync(update => update.SetProperty(review => review.HelpfulCount, review => review.HelpfulCount), ct) == 0)
            throw new KeyNotFoundException();
        var review = await target.AsNoTracking().Select(row => new { row.ProductId, row.CustomerUserId }).SingleAsync(ct);
        if (review.CustomerUserId == customerUserId)
            throw new ProductReviewException("Bạn không thể bình chọn đánh giá của chính mình.");
        var vote = await db.ProductReviewVotes.FindAsync([reviewId, customerUserId], ct);
        var change = vote is null ? 1 : -1;
        if (vote is null)
            db.ProductReviewVotes.Add(new ProductReviewVote
            {
                ProductReviewId = reviewId, CustomerUserId = customerUserId, CreatedAt = clock.GetUtcNow().UtcDateTime
            });
        else
            db.ProductReviewVotes.Remove(vote);
        await db.SaveChangesAsync(ct);
        await target.ExecuteUpdateAsync(update => update.SetProperty(row => row.HelpfulCount, row => row.HelpfulCount + change), ct);
        await transaction.CommitAsync(ct);
        return review.ProductId;
    }

    public Task<int> SetReplyAsync(int reviewId, string? reply, CancellationToken ct = default)
    {
        return UpdateReplyAsync(reviewId, reply?.Trim(), clock.GetUtcNow().UtcDateTime, ct);
    }

    public Task<int> RemoveReplyAsync(int reviewId, CancellationToken ct = default) =>
        UpdateReplyAsync(reviewId, null, null, ct);

    private async Task<int> UpdateReplyAsync(int reviewId, string? reply, DateTime? at, CancellationToken ct)
    {
        var target = Active.Where(review => review.ProductReviewId == reviewId);
        var productId = await target.Select(review => (int?)review.ProductId).SingleOrDefaultAsync(ct);
        if (productId is null) throw new KeyNotFoundException();
        if (at is not null && (string.IsNullOrEmpty(reply) || reply.Length > 1000))
            throw new ProductReviewException("Phản hồi cần từ 1 đến 1.000 ký tự.");
        if (await target.ExecuteUpdateAsync(update => update.SetProperty(review => review.AdminReply, reply)
            .SetProperty(review => review.AdminRepliedAt, at), ct) == 0)
            throw new KeyNotFoundException();
        return productId.Value;
    }

    public async Task<int> DeleteAsync(int reviewId, CancellationToken ct = default)
    {
        var target = Active.Where(review => review.ProductReviewId == reviewId);
        var record = await target.Select(review => new { review.ProductId, review.ImagePaths }).SingleOrDefaultAsync(ct);
        if (record is null || await target.ExecuteUpdateAsync(update => update
            .SetProperty(review => review.DeletedAt, clock.GetUtcNow().UtcDateTime)
            .SetProperty(review => review.ImagePaths, (string?)null), ct) == 0)
            throw new KeyNotFoundException();
        CleanFiles(ReviewImageStore.Paths(record.ImagePaths));
        return record.ProductId;
    }

    public async Task<IResult> OpenImageAsync(Guid key, CancellationToken ct = default)
    {
        var path = ReviewImageStore.Url(key);
        return await Active.AnyAsync(review => review.ImagePaths != null && review.ImagePaths.Contains(path), ct)
            ? images.Open(key) : Results.NotFound();
    }

    private IQueryable<OrderItem> CompletedItems(int productId) =>
        db.OrderItems.Where(item => item.Variant.ProductId == productId && item.Order.Status == OrderStatuses.Completed);

    private static IQueryable<ProductReview> FilterRating(IQueryable<ProductReview> query, int? rating) =>
        rating is >= 1 and <= 5 ? query.Where(review => review.Rating == rating) : query;

    private static string MaskName(string name)
    {
        var tokens = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return "K***";
        var initial = StringInfo.GetNextTextElement(tokens[0]);
        return tokens.Length == 1 ? initial + "***" : initial + "*** " + tokens[^1];
    }

    private static string TruncateName(string name)
    {
        if (name.Length <= 100) return name;
        var indices = StringInfo.ParseCombiningCharacters(name);
        var boundary = indices.Last(index => index <= 100);
        return boundary > 0 ? name[..boundary] : "Khách hàng";
    }

    private void CleanFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try { images.Delete(path); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "Could not remove a product review image.");
            }
        }
    }
}
