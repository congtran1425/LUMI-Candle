using LUMI_Candle.Data;
using LUMI_Candle.Models.Database.Blog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.ViewComponents;

public sealed class BlogNavigationViewComponent(ApplicationDbContext db) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var pending = await db.BlogComments.CountAsync(comment => comment.Status == BlogCommentState.Pending &&
            comment.Article.Status != BlogArticleState.Trashed, HttpContext.RequestAborted);
        return View(pending);
    }
}
