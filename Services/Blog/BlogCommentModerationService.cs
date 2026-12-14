using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Database.Blog;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Blog;

public sealed record BlogPublicComment(int Id, string Author, string Content, DateTimeOffset CreatedAt, int Likes,
    bool IsAuthorReply, bool IsVerifiedBuyer, int? ParentCommentId, bool Liked);

public sealed partial class BlogCommentModerationService(ApplicationDbContext db, TimeProvider clock)
{
    private const int PageSize = 20;
    private const string ModerationLock = "LumiBlogModeration";

    public async Task<object> ListAsync(string? status, int? articleId, string? q, int page, CancellationToken token)
    {
        var state = ParseState(status ?? "pending");
        var term = BlogInput.Text(q, 180, "Tìm bình luận");
        var comments = db.BlogComments.AsNoTracking().Where(c => c.Article.Status != BlogArticleState.Trashed);
        var counts = await comments.GroupBy(c => c.Status).Select(g => new { state = g.Key, count = g.Count() }).ToListAsync(token);
        var lastSevenDays = clock.GetUtcNow().AddDays(-7);
        var reactions7 = await db.BlogReactions.CountAsync(x => x.CreatedAt >= lastSevenDays &&
            db.RelaxArticles.Any(a => a.Id == x.ArticleId && a.Status != BlogArticleState.Trashed), token);
        var query = comments.Where(c => c.Status == state && (articleId == null || articleId == c.ArticleId))
            .Select(c => new
            {
                c.Id, c.ArticleId, c.ParentCommentId, c.Article.Title, c.Article.Slug,
                c.AuthorName, c.Content, c.Status, c.IsAuthorReply, c.IsVerifiedBuyer, c.SpamReason, c.CreatedAt,
                c.ModeratedAt,
                email = db.Users.Where(u => u.Id == c.UserId).Select(u => u.Email).FirstOrDefault(),
                blocked = db.BlogBlockedUsers.Any(u => u.UserId == c.UserId),
                canBlock = c.UserId != null
            });
        if (term.Length != 0)
            query = query.Where(c => c.Content.Contains(term) || c.AuthorName.Contains(term) ||
                (c.email != null && c.email.Contains(term)));
        var count = await query.CountAsync(token);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(count / (double)PageSize)));
        var rows = await query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(token);
        int Count(BlogCommentState key) => counts.Find(x => x.state == key)?.count ?? 0;
        return new
        {
            count, page, pageSize = PageSize,
            stats = new
            {
                pending = Count(BlogCommentState.Pending), approved = Count(BlogCommentState.Approved),
                hidden = Count(BlogCommentState.Hidden), spam = Count(BlogCommentState.Spam), reactions7
            },
            rows = rows.Select(row => new
            {
                row.Id, row.ArticleId, row.ParentCommentId, row.Title, row.Slug, row.AuthorName, row.Content,
                row.IsAuthorReply, row.IsVerifiedBuyer, row.SpamReason, row.CreatedAt, row.ModeratedAt, row.blocked, row.canBlock,
                email = MaskEmail(row.email), status = row.Status.ToString().ToLowerInvariant()
            }),
            articles = await db.RelaxArticles.AsNoTracking().Where(x => x.Status != BlogArticleState.Trashed)
                .OrderBy(x => x.Title).Select(x => new { x.Id, x.Title }).ToListAsync(token)
        };
    }

    public Task<BlogSettings> SettingsAsync(CancellationToken token) =>
        db.BlogSettings.AsNoTracking().SingleAsync(x => x.Id == 1, token);

    public async Task SaveSettingsAsync(BlogSettingsInput input, CancellationToken token)
    {
        var words = BlogInput.Text(input.BlockedKeywords, 1000, "Từ khóa chặn");
        await using var transaction = await BlogTransaction.BeginAsync(db, ModerationLock, token);
        var settings = await db.BlogSettings.SingleAsync(x => x.Id == 1, token);
        settings.RequireApproval = input.RequireApproval;
        settings.AutoApproveBuyers = input.AutoApproveBuyers;
        settings.HoldCommentsWithLinks = input.HoldCommentsWithLinks;
        settings.AllowGuestComments = input.AllowGuestComments;
        settings.BlockedKeywords = string.Join(", ", Keywords(words).Distinct(StringComparer.OrdinalIgnoreCase));
        if (settings.BlockedKeywords.Length > 1000) throw BlogRequestException.Invalid("Từ khóa chặn tối đa 1000 ký tự.");
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    public async Task ModerateAsync(int[] ids, string action, string? admin, bool blockUser, CancellationToken token)
    {
        BlogInput.Ids(ids);
        await using var transaction = await BlogTransaction.BeginAsync(db, ModerationLock, token);
        if (action == "delete")
        {
            var removed = await db.BlogComments.Where(x => ids.Contains(x.Id) ||
                    (x.ParentCommentId.HasValue && ids.Contains(x.ParentCommentId.Value))).ExecuteDeleteAsync(token);
            if (removed == 0) throw BlogRequestException.Missing("Không tìm thấy bình luận.");
        }
        else
        {
            var comments = await db.BlogComments.Where(x => ids.Contains(x.Id)).ToListAsync(token);
            if (comments.Count != ids.Length) throw BlogRequestException.Conflict("Danh sách bình luận đã thay đổi.");
            var status = action switch
            {
                "approve" => BlogCommentState.Approved,
                "hide" => BlogCommentState.Hidden,
                "spam" => BlogCommentState.Spam,
                _ => throw BlogRequestException.Invalid("Thao tác kiểm duyệt không hợp lệ.")
            };
            foreach (var comment in comments)
            {
                SetState(comment, status, admin, clock.GetUtcNow());
                if (blockUser && status == BlogCommentState.Spam && comment.UserId != null &&
                    await db.BlogBlockedUsers.FindAsync([comment.UserId], token) is null)
                    db.BlogBlockedUsers.Add(new BlogBlockedUser
                    {
                        UserId = comment.UserId, BlockedByUserId = admin, BlockedAt = clock.GetUtcNow()
                    });
            }
            await db.SaveChangesAsync(token);
        }
        await transaction.CommitAsync(token);
    }

    public async Task ReplyAsync(int id, string? content, string? admin, CancellationToken token)
    {
        var message = CommentText(content);
        var now = clock.GetUtcNow();
        await using var transaction = await BlogTransaction.BeginAsync(db, ModerationLock, token);
        var parent = await db.BlogComments.SingleOrDefaultAsync(x => x.Id == id, token)
            ?? throw BlogRequestException.Missing("Không tìm thấy bình luận.");
        if (parent.ParentCommentId.HasValue) throw BlogRequestException.Invalid("Chỉ có thể trả lời bình luận gốc.");
        if (parent.Status == BlogCommentState.Pending) SetState(parent, BlogCommentState.Approved, admin, now);
        if (parent.Status != BlogCommentState.Approved) throw BlogRequestException.Invalid("Hãy duyệt bình luận trước khi trả lời.");
        db.BlogComments.Add(new BlogComment
        {
            ArticleId = parent.ArticleId, ParentCommentId = parent.Id, AuthorName = "LUMI Candle", IsAuthorReply = true,
            Content = message, Status = BlogCommentState.Approved, CreatedAt = now, ModeratedAt = now, ModeratedByUserId = admin
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    public async Task<object> ReactionSummaryAsync(int days, CancellationToken token)
    {
        if (days is not (7 or 30)) throw BlogRequestException.Invalid("Chọn khoảng 7 hoặc 30 ngày.");
        var start = clock.GetUtcNow().AddDays(-days);
        var rows = await (from reaction in db.BlogReactions.AsNoTracking()
                          join article in db.RelaxArticles on reaction.ArticleId equals article.Id
                          where reaction.CreatedAt >= start && article.Status != BlogArticleState.Trashed
                          group reaction by new { article.Id, article.Title } into groupRows
                          orderby groupRows.Count() descending, groupRows.Key.Id
                          select new
                          {
                              articleId = groupRows.Key.Id, groupRows.Key.Title, total = groupRows.Count(),
                              love = groupRows.Count(x => x.ReactionType == BlogReactionType.Love),
                              warm = groupRows.Count(x => x.ReactionType == BlogReactionType.Warm),
                              helpful = groupRows.Count(x => x.ReactionType == BlogReactionType.Helpful),
                              calm = groupRows.Count(x => x.ReactionType == BlogReactionType.Calm)
                          }).ToListAsync(token);
        return new { days, rows };
    }

    public async Task<bool> SubmitAsync(int articleId, int? parentId, string? authorId, string? guestName, string? message,
        string? ipHash, CancellationToken token)
    {
        var content = CommentText(message);
        var now = clock.GetUtcNow();
        await using var transaction = await BlogTransaction.BeginAsync(db, ModerationLock, token);
        var allow = await db.RelaxArticles.AnyAsync(x => x.Id == articleId && x.Status == BlogArticleState.Published &&
            x.PublishedAt <= now && x.AllowComments, token);
        if (!allow) throw BlogRequestException.Missing("Bài viết hiện không nhận bình luận.");
        var settings = await SettingsAsync(token);
        if (authorId is null && !settings.AllowGuestComments)
            throw new BlogRequestException(401, "Hãy đăng nhập trước khi bình luận.");
        if (authorId is not null && await db.BlogBlockedUsers.AnyAsync(x => x.UserId == authorId, token))
            throw new BlogRequestException(403, "Tài khoản này đã bị chặn bình luận.");
        if (authorId is not null && await db.BlogComments.CountAsync(x => x.UserId == authorId && x.CreatedAt >= now.AddMinutes(-10), token) >= 5 ||
            ipHash is not null && await db.BlogComments.CountAsync(x => x.IpHash == ipHash && x.CreatedAt >= now.AddHours(-1), token) >= 20)
            throw new BlogRequestException(429, "Bạn thao tác hơi nhanh, thử lại sau ít phút nhé.");
        if (authorId is not null && await db.BlogComments.AnyAsync(x => x.UserId == authorId && x.ArticleId == articleId &&
                x.Content == content && x.CreatedAt >= now.AddMinutes(-1), token))
            throw BlogRequestException.Invalid("Bạn vừa gửi một bình luận giống nội dung này.");
        if (parentId is not null && !await db.BlogComments.AnyAsync(x => x.Id == parentId && x.ArticleId == articleId &&
                x.ParentCommentId == null && x.Status == BlogCommentState.Approved, token))
            throw BlogRequestException.Invalid("Bình luận gốc không còn hiển thị.");
        var user = authorId is null ? null : await db.Users.FindAsync([authorId], token);
        if (authorId is not null && user is null) throw new BlogRequestException(401, "Hãy đăng nhập lại.");
        var name = user?.DisplayName ?? BlogInput.Text(guestName, 100, "Tên hiển thị");
        if (string.IsNullOrWhiteSpace(name)) throw BlogRequestException.Invalid("Hãy nhập tên hiển thị.");
        var buyer = authorId != null && await db.Orders.AnyAsync(o => o.CustomerUserId == authorId && o.Status == OrderStatuses.Completed, token);
        var (state, reason) = Evaluate(settings, content, buyer);
        db.BlogComments.Add(new BlogComment
        {
            ArticleId = articleId, ParentCommentId = parentId, UserId = authorId, AuthorName = name[..Math.Min(100, name.Length)],
            Content = content, CreatedAt = now, IsVerifiedBuyer = buyer, Status = state, SpamReason = reason, IpHash = ipHash
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return state == BlogCommentState.Approved;
    }

    public async Task<BlogPublicCommentPage> PublicCommentsAsync(int articleId, string visitorKey, int page, bool oldest, CancellationToken token)
    {
        const int pageSize = 10;
        var comments = db.BlogComments.AsNoTracking().Where(x => x.ArticleId == articleId && x.Status == BlogCommentState.Approved &&
            (x.ParentComment == null || x.ParentComment.Status == BlogCommentState.Approved));
        var roots = comments.Where(x => x.ParentCommentId == null);
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        var ordered = oldest ? roots.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            : roots.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id);
        var ids = ordered.Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Id);
        var items = comments.Where(x => ids.Contains(x.Id) || x.ParentCommentId != null && ids.Contains(x.ParentCommentId.Value))
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new BlogPublicComment(x.Id, x.AuthorName, x.Content, x.CreatedAt, x.LikeCount, x.IsAuthorReply,
                x.IsVerifiedBuyer, x.ParentCommentId, db.BlogCommentLikes.Any(l => l.CommentId == x.Id && l.VisitorKey == visitorKey)));
        var discussion = await db.RelaxArticles.AsNoTracking().AsSingleQuery().Where(article => article.Id == articleId)
            .Select(article => new { Total = comments.Count(), Threads = roots.Count(), Items = items.ToList() })
            .SingleOrDefaultAsync(token);
        return discussion is null ? new BlogPublicCommentPage([], 0, 0) :
            new BlogPublicCommentPage(discussion.Items, discussion.Total, Math.Max(0, discussion.Threads - page * pageSize));
    }

    public async Task ToggleLikeAsync(int articleId, int commentId, string visitorKey, CancellationToken token)
    {
        await using var transaction = await BlogTransaction.BeginAsync(db, ModerationLock, token);
        var comment = await db.BlogComments.SingleOrDefaultAsync(x => x.ArticleId == articleId && x.Id == commentId &&
            x.Status == BlogCommentState.Approved && (x.ParentComment == null || x.ParentComment.Status == BlogCommentState.Approved) &&
            x.Article.Status == BlogArticleState.Published && x.Article.PublishedAt <= clock.GetUtcNow(), token)
            ?? throw BlogRequestException.Missing("Bình luận không còn hiển thị.");
        var like = await db.BlogCommentLikes.FindAsync([commentId, visitorKey], token);
        if (like is null)
        {
            db.BlogCommentLikes.Add(new BlogCommentLike { CommentId = commentId, VisitorKey = visitorKey, CreatedAt = clock.GetUtcNow() });
            comment.LikeCount++;
        }
        else
        {
            db.BlogCommentLikes.Remove(like);
            comment.LikeCount = Math.Max(0, comment.LikeCount - 1);
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    public static (BlogCommentState State, string? Reason) Evaluate(BlogSettings settings, string content, bool verifiedBuyer)
    {
        var keyword = Keywords(settings.BlockedKeywords).FirstOrDefault(word => content.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (keyword is not null) return (BlogCommentState.Pending, $"Từ khóa chặn: {keyword[..Math.Min(180, keyword.Length)]}");
        var links = Links().Matches(content).Count;
        if (links > 0 && settings.HoldCommentsWithLinks)
            return (BlogCommentState.Pending, $"Chứa {links} đường dẫn");
        return settings.RequireApproval && !(verifiedBuyer && settings.AutoApproveBuyers)
            ? (BlogCommentState.Pending, null) : (BlogCommentState.Approved, null);
    }

    private static BlogCommentState ParseState(string state) => state switch
    {
        "pending" => BlogCommentState.Pending,
        "approved" => BlogCommentState.Approved,
        "hidden" => BlogCommentState.Hidden,
        "spam" => BlogCommentState.Spam,
        _ => throw BlogRequestException.Invalid("Trạng thái bình luận không hợp lệ.")
    };

    private static void SetState(BlogComment comment, BlogCommentState state, string? admin, DateTimeOffset now)
    {
        comment.Status = state;
        comment.ModeratedByUserId = admin;
        comment.ModeratedAt = now;
    }

    private static string CommentText(string? content)
    {
        var message = BlogInput.Text(content, 2000, "Bình luận");
        if (message.Length == 0) throw BlogRequestException.Invalid("Hãy nhập nội dung bình luận.");
        return message.ReplaceLineEndings("\n");
    }

    private static string[] Keywords(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? MaskEmail(string? email)
    {
        if (email is null) return null;
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        return email[..Math.Min(at, 3)] + "***" + email[at..];
    }

    [GeneratedRegex(@"\b(?:https?://|www\.)\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Links();
}

public sealed record BlogPublicCommentPage(IReadOnlyList<BlogPublicComment> Items, int Total, int Remaining);
