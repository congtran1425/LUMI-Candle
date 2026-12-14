using System.Security.Cryptography;
using System.Text;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database.Blog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LUMI_Candle.Services.Blog;

public sealed class BlogAudienceService(ApplicationDbContext db, BlogArticleService articles, TimeProvider clock, IMemoryCache cache)
{
    private const string VisitorCookie = "lumi_blog_visitor";
    private static readonly object RequestVisitorKey = new();
    private static readonly byte[] IpSalt = RandomNumberGenerator.GetBytes(32);

    public static string VisitorKey(HttpContext context, string? userId)
    {
        if (userId is not null) return Digest("user:" + userId);
        if (context.Items.TryGetValue(RequestVisitorKey, out var key) && key is string current)
            return current;
        if (!context.Request.Cookies.TryGetValue(VisitorCookie, out var visitor) || visitor.Length != 64 ||
            !visitor.All(Uri.IsHexDigit))
        {
            visitor = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            context.Response.Cookies.Append(VisitorCookie, visitor, new CookieOptions
            {
                HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromDays(365), IsEssential = true
            });
        }
        var visitorKey = Digest("visitor:" + visitor);
        context.Items[RequestVisitorKey] = visitorKey;
        return visitorKey;
    }

    public static string? HashIp(HttpContext context) => context.Connection.RemoteIpAddress is { } address
        ? Convert.ToHexString(HMACSHA256.HashData(IpSalt, address.MapToIPv6().GetAddressBytes()))
        : null;

    public async Task<int> PublicIdAsync(string slug, CancellationToken token)
    {
        var id = await articles.PublicArticles(clock.GetUtcNow()).Where(x => x.Slug == slug)
            .Select(x => x.Id).SingleOrDefaultAsync(token);
        return id != 0 ? id : throw BlogRequestException.Missing("Không tìm thấy bài viết.");
    }

    public async Task CountViewAsync(int id, HttpContext context, string? userId, CancellationToken token)
    {
        var agent = context.Request.Headers.UserAgent.ToString();
        if (agent.Contains("bot", StringComparison.OrdinalIgnoreCase) ||
            agent.Contains("crawler", StringComparison.OrdinalIgnoreCase) ||
            agent.Contains("spider", StringComparison.OrdinalIgnoreCase))
            return;

        var key = $"blog:view:{id}:{VisitorKey(context, userId)}";
        lock (cache)
        {
            if (cache.TryGetValue(key, out _)) return;
            cache.Set(key, true, TimeSpan.FromHours(6));
        }

        var day = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                MERGE dbo.BlogArticleViews WITH (HOLDLOCK) AS target
                USING (SELECT {id} AS ArticleId, {day} AS [Day]
                    WHERE EXISTS (SELECT 1 FROM dbo.RelaxArticles WHERE Id = {id})) AS source
                ON source.ArticleId = target.ArticleId AND source.[Day] = target.[Day]
                WHEN MATCHED THEN UPDATE SET [Count] = target.[Count] + 1
                WHEN NOT MATCHED THEN INSERT (ArticleId, [Day], [Count]) VALUES (source.ArticleId, source.[Day], 1);
                """, token);
        }
        catch
        {
            cache.Remove(key);
            throw;
        }
    }

    public async Task<BlogPublicReactions> ReactionsAsync(int id, string visitor, CancellationToken token)
    {
        var rows = await db.BlogReactions.AsNoTracking().Where(reaction => reaction.ArticleId == id)
            .GroupBy(reaction => reaction.ReactionType)
            .Select(group => new
            {
                Type = (int)group.Key,
                Count = group.Count(),
                Selected = group.Count(reaction => reaction.VisitorKey == visitor) != 0
            }).ToListAsync(token);
        return new BlogPublicReactions(rows.Select(row => new BlogReactionCount(row.Type, row.Count)).ToArray(),
            rows.Where(row => row.Selected).Select(row => (int?)row.Type).SingleOrDefault());
    }

    public async Task AddReactionAsync(int id, BlogReactionType? type, string visitor, string? userId, CancellationToken token)
    {
        if (type.HasValue && !Enum.IsDefined(type.Value)) throw BlogRequestException.Invalid("Cảm xúc không hợp lệ.");
        await using var transaction = await BlogTransaction.BeginAsync(db, $"LumiBlogReaction:{id}:{visitor}", token);
        var reaction = await db.BlogReactions.SingleOrDefaultAsync(x => x.ArticleId == id && x.VisitorKey == visitor, token);
        if (type is null)
        {
            if (reaction is not null) db.BlogReactions.Remove(reaction);
        }
        else if (reaction is null)
        {
            db.BlogReactions.Add(new BlogReaction
            {
                ArticleId = id, VisitorKey = visitor, UserId = userId, ReactionType = type.Value, CreatedAt = clock.GetUtcNow()
            });
        }
        else
        {
            reaction.ReactionType = type.Value;
            reaction.CreatedAt = clock.GetUtcNow();
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    private static string Digest(string message) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message)));
}
