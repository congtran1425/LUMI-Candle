using LUMI_Candle.Services.Blog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[AttributeUsage(AttributeTargets.Class)]
public sealed class BlogRequestAttribute : ActionFilterAttribute, IExceptionFilter
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
            context.Result = new BadRequestObjectResult(new { message = "Dữ liệu gửi lên không hợp lệ." });
    }

    public void OnException(ExceptionContext context)
    {
        var error = context.Exception switch
        {
            BlogRequestException request => request,
            DbUpdateConcurrencyException => BlogRequestException.Conflict("Bài đã được sửa ở nơi khác. Hãy tải lại trang."),
            SqlException { Number: 51037 or 1205 } => BlogRequestException.Conflict("Đang có thay đổi khác. Hãy thử lại."),
            DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 or 547 or 1205 } } =>
                BlogRequestException.Conflict("Dữ liệu đã thay đổi. Hãy tải lại trang."),
            _ => null
        };
        if (error is null) return;
        context.Result = new ObjectResult(new { message = error.Message, block = error.Block }) { StatusCode = error.Status };
        context.ExceptionHandled = true;
    }
}
