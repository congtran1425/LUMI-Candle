using System.Security.Claims;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Customers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[Authorize(Policy = CustomerAccountDefaults.Policy)]
[AutoValidateAntiforgeryToken]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class CustomerAccountController(CustomerOrderQueryService orders, IOrderService commands,
    WishlistService wishlist, ApplicationDbContext db, TimeProvider clock) : Controller
{
    private string? UserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

    [HttpGet("/Home/Account")]
    public async Task<IActionResult> Account(CancellationToken cancellationToken) =>
        UserId is { } userId ? View(await orders.GetAccountAsync(userId, cancellationToken)) : Challenge();

    [HttpGet("/Home/Orders")]
    public async Task<IActionResult> Orders(string? status, string? q, int page = 1, CancellationToken cancellationToken = default) =>
        UserId is { } userId ? View(await orders.GetOrdersAsync(userId, status, q, page, cancellationToken)) : Challenge();

    [HttpGet("/Home/OrderDetail/{orderCode}")]
    public async Task<IActionResult> OrderDetail(string orderCode, CancellationToken cancellationToken)
    {
        if (UserId is not { } userId) return Challenge();
        var detail = await orders.GetDetailAsync(userId, orderCode, cancellationToken);
        return detail is null ? NotFound() : View(detail);
    }

    [HttpGet("/Home/Wishlist")]
    public async Task<IActionResult> Wishlist(CancellationToken ct)
    {
        if (UserId is not { } userId) return Challenge();
        if (!await IsActiveCustomerAsync(userId, ct)) return LockedAccount();

        return View(new CustomerWishlistPage(await orders.GetNavigationAsync(userId, ct),
            await wishlist.GetPageAsync(userId, ct)));
    }

    [HttpGet("/Home/Wishlist/Ids")]
    public async Task<IActionResult> WishlistIds(CancellationToken ct)
    {
        if (UserId is not { } userId) return Challenge();
        if (!await IsActiveCustomerAsync(userId, ct)) return LockedAccount();
        return Ok(await wishlist.GetProductIdsAsync(userId, ct));
    }

    [HttpPost("/Home/Wishlist/Toggle/{productId:int}")]
    [EnableRateLimiting("wishlist")]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> ToggleWishlist(int productId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] WishlistToggleInput? input, CancellationToken ct)
    {
        if (UserId is not { } userId) return Challenge();
        if (!await IsActiveCustomerAsync(userId, ct)) return LockedAccount();
        if (!ModelState.IsValid || productId < 1) return BadRequest(new { message = "Sản phẩm không hợp lệ." });

        try
        {
            return Ok(await wishlist.ToggleAsync(userId, productId, ct, input?.Saved));
        }
        catch (WishlistException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    [HttpPost("/Home/Wishlist/Merge")]
    [EnableRateLimiting("wishlist")]
    [RequestSizeLimit(65536)]
    public async Task<IActionResult> MergeWishlist([FromBody] WishlistMergeInput? input, CancellationToken ct)
    {
        if (UserId is not { } userId) return Challenge();
        if (!await IsActiveCustomerAsync(userId, ct)) return LockedAccount();
        if (!ModelState.IsValid || input?.Skus is null)
            return BadRequest(new { message = "Danh sách mã sản phẩm không hợp lệ." });

        try
        {
            return Ok(await wishlist.MergeAsync(userId, input.Skus, ct));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (WishlistException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    [HttpGet("/Home/Wishlist/CartLine/{productId:int}")]
    public async Task<IActionResult> WishlistCartLine(int productId, CancellationToken ct)
    {
        if (UserId is not { } userId) return Challenge();
        if (!await IsActiveCustomerAsync(userId, ct)) return LockedAccount();

        try
        {
            var line = await wishlist.GetCartLineAsync(userId, productId, ct);
            return line is null ? NotFound() : Ok(line with { Image = Url.Content(line.Image)! });
        }
        catch (WishlistException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    [HttpPost("/Home/Reorder/{orderCode}")]
    [EnableRateLimiting("wishlist")]
    public async Task<IActionResult> Reorder(string orderCode, CancellationToken ct)
    {
        if (UserId is not { } userId) return Challenge();
        if (Request.HasFormContentType)
        {
            TempData["CustomerOrderMessage"] = "Chưa thêm sản phẩm vào giỏ. Hãy bật JavaScript hoặc tải lại trang rồi bấm Mua lại.";
            return RedirectToAction(nameof(Orders));
        }
        if (!await IsActiveCustomerAsync(userId, ct)) return LockedAccount();

        try
        {
            var result = await orders.GetReorderItemsAsync(userId, orderCode, ct);
            return result is null ? NotFound() : Ok(result with
            {
                Added = result.Added.Select(line => line with { Image = Url.Content(line.Image)! }).ToArray()
            });
        }
        catch (InvalidOrderTransitionException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    [HttpPost("/Home/CancelOrder/{orderCode}")]
    public async Task<IActionResult> CancelOrder(string orderCode, string? returnTo, string? status, string? q,
        int page = 1, CancellationToken cancellationToken = default)
    {
        if (UserId is not { } userId) return Challenge();
        if (orderCode.Length > 50) return NotFound();

        try
        {
            await commands.CancelCustomerOrderAsync(userId, orderCode, cancellationToken);
            TempData["CustomerOrderSuccess"] = "Bạn đã hủy đơn.";
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOrderTransitionException)
        {
            TempData["CustomerOrderMessage"] = "Đơn không còn chờ xác nhận. Liên hệ LUMI nếu cần hỗ trợ.";
        }
        catch (CheckoutBusyException)
        {
            TempData["CustomerOrderMessage"] = "Hệ thống đang xử lý đơn hàng. Vui lòng thử hủy lại sau giây lát.";
        }

        return returnTo == "list"
            ? RedirectToAction(nameof(Orders), new { status, q, page })
            : RedirectToAction(nameof(OrderDetail), new { orderCode });
    }

    private Task<bool> IsActiveCustomerAsync(string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return db.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.LockedAt == null &&
            (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd <= now), ct);
    }

    private IActionResult LockedAccount() =>
        StatusCode(StatusCodes.Status403Forbidden, new { message = "Tài khoản đã bị tạm khóa. Vui lòng liên hệ LUMI để được hỗ trợ." });
}
