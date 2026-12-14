using System.Security.Claims;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Checkout;
using Microsoft.AspNetCore.Mvc;

namespace LUMI_Candle.Controllers;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class OrderReceiptController(CustomerOrderQueryService orders, CheckoutPaymentAccess access) : Controller
{
    [HttpGet("/Home/OrderSuccess/{orderCode}")]
    public async Task<IActionResult> Success(string orderCode, string? key, CancellationToken cancellationToken)
    {
        var userId = User.IsInRole(CustomerAccountDefaults.Role) ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        var receipt = await orders.GetReceiptAsync(orderCode, userId, access.ReadReceiptKey(key), cancellationToken);
        if (receipt is null)
            return NotFound();

        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        return View(receipt);
    }
}
