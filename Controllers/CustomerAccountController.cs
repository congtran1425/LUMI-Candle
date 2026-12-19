using System.Security.Claims;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LUMI_Candle.Controllers;

[Authorize(Policy = CustomerAccountDefaults.Policy)]
[AutoValidateAntiforgeryToken]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class CustomerAccountController(CustomerOrderQueryService orders, IOrderService commands) : Controller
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
}
