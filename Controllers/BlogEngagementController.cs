using System.Security.Claims;
using LUMI_Candle.Services.Blog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LUMI_Candle.Controllers;

[Route("Home/Relax/{slug}")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[BlogRequest]
public sealed class BlogEngagementController(BlogAudienceService audience, BlogCommentModerationService comments) : Controller
{
    public sealed record CommentInput(string? Content, int? ParentId, string? GuestName, string? Website);
    private string? UserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

    [HttpGet("Engagement")]
    public async Task<IActionResult> Engagement(string slug, CancellationToken token, int page = 1, string? sort = null)
    {
        var id = await audience.PublicIdAsync(slug, token);
        var visitor = BlogAudienceService.VisitorKey(HttpContext, UserId);
        var discussion = await comments.PublicCommentsAsync(id, visitor, page, sort == "oldest", token);
        return Ok(new
        {
            comments = discussion.Items,
            commentTotal = discussion.Total,
            remaining = discussion.Remaining,
            reactions = await audience.ReactionsAsync(id, visitor, token)
        });
    }

    [HttpPost("Comments")]
    [EnableRateLimiting("blog-write")]
    public async Task<IActionResult> AddComment(string slug, [FromBody] CommentInput input, CancellationToken token)
    {
        var id = await audience.PublicIdAsync(slug, token);
        if (!string.IsNullOrWhiteSpace(input.Website))
            return Ok(new { approved = false });
        var approved = await comments.SubmitAsync(id, input.ParentId, UserId, input.GuestName, input.Content,
            BlogAudienceService.HashIp(HttpContext), token);
        return Ok(new { approved });
    }

    [HttpPost("Comments/{id:int}/Like")]
    [EnableRateLimiting("blog-write")]
    public async Task<IActionResult> Like(string slug, int id, CancellationToken token)
    {
        var articleId = await audience.PublicIdAsync(slug, token);
        await comments.ToggleLikeAsync(articleId, id, BlogAudienceService.VisitorKey(HttpContext, UserId), token);
        return Ok(new { saved = true });
    }

    [HttpPost("Reaction")]
    [EnableRateLimiting("blog-reaction")]
    public async Task<IActionResult> React(string slug, [FromBody] BlogReactionInput input, CancellationToken token)
    {
        var articleId = await audience.PublicIdAsync(slug, token);
        await audience.AddReactionAsync(articleId, input.ReactionType, BlogAudienceService.VisitorKey(HttpContext, UserId), UserId, token);
        return Ok(new { saved = true });
    }
}
