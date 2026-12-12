using System.Security.Claims;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[Route("Admin")]
[Authorize(Policy = AccessPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminController(
    IWebHostEnvironment environment,
    AdminAccessOptions adminAccess,
    IConfiguration configuration,
    IAdminOrderQueryService orderQueries,
    IOrderService orderService,
    ICatalogService catalog,
    AdminDashboardQueryService dashboard,
    ILogger<AdminController> logger,
    CustomerCommunicationStore communications) : Controller
{
    public const string AuthenticationScheme = "LumiAdminDemo";
    public const string AccessPolicy = "LumiAdminAccess";

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (!environment.IsDevelopment())
        {
            context.Result = NotFound();
            return;
        }

        var action = context.ActionDescriptor.RouteValues["action"];
        if (!adminAccess.RequireAuthentication && action is nameof(Login) or nameof(Logout))
        {
            context.Result = RedirectToAction(nameof(Dashboard));
        }
    }

    [AllowAnonymous]
    [HttpGet("Login")]
    public IActionResult Login(string? returnUrl)
    {
        return View(new AdminLoginModel(null, returnUrl));
    }

    [AllowAnonymous]
    [HttpPost("Login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(string? username, string? password, string? returnUrl)
    {
        if (username?.Trim() != "admin" || password != "lumi123")
        {
            ModelState.AddModelError(string.Empty, "Tên đăng nhập hoặc mật khẩu không chính xác.");
            return View(new AdminLoginModel(username, returnUrl));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], AuthenticationScheme);
        await HttpContext.SignInAsync(AuthenticationScheme, new ClaimsPrincipal(identity));

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Dashboard));
    }

    [HttpPost("Logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet("")]
    [HttpGet("Dashboard")]
    public IActionResult Dashboard() => View();

    [HttpGet("Dashboard/Data")]
    public async Task<IActionResult> DashboardData(CancellationToken cancellationToken) =>
        Ok(await dashboard.GetAsync(cancellationToken));

    [HttpGet("Support")]
    public async Task<IActionResult> Support(CancellationToken cancellationToken) =>
        View(await communications.GetInboxAsync(cancellationToken));

    [HttpGet("Products")]
    public IActionResult Products() => View();

    [HttpGet("Products/Data")]
    public async Task<IActionResult> ProductsData(CancellationToken cancellationToken) =>
        Ok(await catalog.GetAdminCatalogAsync(cancellationToken));

    [HttpPost("Products/Data")]
    [Consumes("application/json")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> CreateProduct([FromBody] SaveAdminProductRequest request, CancellationToken cancellationToken) =>
        WriteProductAsync(() => catalog.CreateAdminProductAsync(request, cancellationToken));

    [HttpPut("Products/Data/{id:int}")]
    [Consumes("application/json")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateProduct(int id, [FromBody] SaveAdminProductRequest request, CancellationToken cancellationToken) =>
        WriteProductAsync(() => catalog.UpdateAdminProductAsync(id, request, cancellationToken));

    [HttpPost("Products/Data")]
    [HttpPut("Products/Data/{id:int}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ProductImageStore.MaxBytes + 256 * 1024)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SaveProductWithImage([FromRoute] int? id, [FromForm] SaveAdminProductRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.Form.Files.Count != 1 || request.Image is null || request.RemoveImage)
            ModelState.AddModelError(nameof(request.Image), "Vui lòng chọn đúng một ảnh sản phẩm.");

        return WriteProductAsync(() => id.HasValue
            ? catalog.UpdateAdminProductAsync(id.Value, request, cancellationToken)
            : catalog.CreateAdminProductAsync(request, cancellationToken));
    }

    [HttpPost("Products/Data/{id:int}/Stop")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> StopProduct(int id, [FromBody] StopAdminProductRequest request, CancellationToken cancellationToken) =>
        WriteProductAsync(() => catalog.StopSellingAsync(id, request.UpdatedAt, cancellationToken));

    private async Task<IActionResult> WriteProductAsync(Func<Task<AdminCatalogProduct>> write)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        try
        {
            return Ok(await write());
        }
        catch (KeyNotFoundException exception)
        {
            return NotFound(new { message = exception.Message });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Product image storage failed");
            return StatusCode(500, new { message = "Không thể lưu tệp ảnh. Hãy kiểm tra thư mục lưu ảnh rồi thử lại." });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new
            {
                code = "catalog_changed",
                message = "Sản phẩm hoặc biến thể vừa thay đổi. Hãy tải dữ liệu mới trước khi lưu lại."
            });
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Conflict(new { message = "Mã SKU hoặc tên biến thể đã được sử dụng." });
        }
    }

    [HttpGet("Orders")]
    public IActionResult Orders()
    {
        ViewData["UseDatabaseOrders"] = configuration.GetValue("Database:UseAdminOrders", false);
        return View();
    }

    [HttpGet("Orders/Data")]
    public async Task<IActionResult> OrderData(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        return Json(await orderQueries.GetOrdersAsync(cancellationToken));
    }

    [HttpGet("Orders/{orderId:int}")]
    public async Task<IActionResult> OrderDetail(int orderId, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        var order = await orderQueries.GetOrderAsync(orderId, cancellationToken);
        return order is null ? NotFound() : Json(order);
    }

    [HttpPost("Orders/{orderId:int}/confirm")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmOrder(int orderId, [FromBody] ConfirmOrderRequest request, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);
        try
        {
            await orderService.ConfirmAsync(orderId, request.ShippingFee, request.Note, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOrderTransitionException exception)
        {
            return Conflict(new { message = exception.Message });
        }
        catch (ArgumentOutOfRangeException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpPost("Orders/{orderId:int}/cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelOrder(int orderId, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        try
        {
            await orderService.TransitionAsync(orderId, OrderStatuses.Cancelled, "Đã hủy bởi Admin.", cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOrderTransitionException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    [HttpPost("Orders/{orderId:int}/transition")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TransitionOrder(int orderId, [FromBody] TransitionOrderRequest request, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);
        try
        {
            await orderService.TransitionAsync(orderId, request.NewStatus, request.Note, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOrderTransitionException exception)
        {
            return Conflict(new { message = exception.Message });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    public sealed record ConfirmOrderRequest(decimal ShippingFee, string? Note = null);
    public sealed record TransitionOrderRequest(string NewStatus, string? Note = null);
}
