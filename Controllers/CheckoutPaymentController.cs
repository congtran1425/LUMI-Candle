using LUMI_Candle.Models.Database;
using LUMI_Candle.Services.Checkout;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace LUMI_Candle.Controllers;

[Route("checkout/zalopay")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class CheckoutPaymentController(
    CheckoutPaymentAccess access, ZaloPayCheckout checkout, ZaloPayGateway gateway, TimeProvider clock,
    ILogger<CheckoutPaymentController> logger) : Controller
{
    [HttpGet("pay")]
    public async Task<IActionResult> Payment(string? key, CancellationToken cancellationToken)
    {
        var payment = await FindAsync(key, cancellationToken);
        if (payment is null)
            return NotFound();

        Response.Headers["Referrer-Policy"] = "no-referrer";
        ViewData["PaymentKey"] = key;
        return View(Describe(payment));
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(string? key, CancellationToken cancellationToken)
    {
        var payment = access.ReadKey(key) is { } requestId ? await checkout.ReadStatusAsync(requestId, cancellationToken) : null;
        return payment is null ? NotFound() : Ok(Describe(payment));
    }

    [HttpGet("qr")]
    public async Task<IActionResult> Qr(string? key, CancellationToken cancellationToken)
    {
        var payment = await FindAsync(key, cancellationToken);
        if (payment is null || !Describe(payment).CanPay || (payment.QrCode ?? payment.OrderUrl) is not { } qr)
            return NotFound();

        using var data = QRCodeGenerator.GenerateQrCode(qr, QRCodeGenerator.ECCLevel.M);
        using var image = new PngByteQRCode(data);
        return File(image.GetGraphic(8), "image/png");
    }

    [HttpPost("callback")]
    [RequestSizeLimit(16_384)]
    public async Task<IActionResult> Callback([FromBody] ZaloPayCallback? callback, CancellationToken cancellationToken)
    {
        var notice = callback is null ? null : gateway.ReadCallback(callback);
        if (notice is null)
            return CallbackResult(-1, "Invalid callback");

        try
        {
            var accepted = await checkout.ConfirmAsync(notice.AppTransactionId, notice.Amount, notice.ProviderTransactionId, cancellationToken);
            return accepted ? CallbackResult(1, "Success") : CallbackResult(-1, "Order or amount mismatch");
        }
        catch (DbUpdateException)
        {
            logger.LogWarning("Unable to persist a signed ZaloPay callback.");
            return CallbackResult(0, "Retry");
        }
    }

    private Task<ZaloPayPayment?> FindAsync(string? key, CancellationToken cancellationToken) =>
        access.ReadKey(key) is { } requestId ? checkout.FindAsync(requestId, cancellationToken) : Task.FromResult<ZaloPayPayment?>(null);

    private CheckoutPaymentDetails Describe(ZaloPayPayment payment)
    {
        var expiresAt = DateTime.SpecifyKind(payment.ExpiresAt, DateTimeKind.Utc);
        var canPay = payment.State == ZaloPayPaymentStates.Pending && expiresAt > clock.GetUtcNow().UtcDateTime;
        return new CheckoutPaymentDetails(payment.Order.OrderCode, payment.Order.TotalAmount!.Value, payment.State,
            expiresAt, canPay, canPay && (payment.QrCode is not null || payment.OrderUrl is not null),
            payment.QrCode is not null, canPay ? payment.OrderUrl : null, payment.Order.VoucherCode, payment.Order.DiscountAmount);
    }

    private IActionResult CallbackResult(int code, string message) =>
        Ok(new { return_code = code, return_message = message });
}
