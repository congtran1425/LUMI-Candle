using System.ComponentModel.DataAnnotations;
using System.Globalization;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Checkout;
using LUMI_Candle.Services.Vouchers;
using LUMI_Candle.Services.Promotions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LUMI_Candle.Controllers;

[Route("Home/Vouchers")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[EnableRateLimiting("voucher")]
[RequestSizeLimit(24_576)]
[AutoValidateAntiforgeryToken]
public sealed class VoucherController(
    IConfiguration configuration, IPricingService pricing, VoucherService vouchers, UserManager<CustomerUser> users, TimeProvider clock) : Controller
{
    [HttpPost("Available")]
    public async Task<IActionResult> Available([FromBody] VoucherBasketRequest? input, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseCustomerCheckout", false))
            return NotFound();

        var context = await BasketAsync(input, cancellationToken);
        if (context is null)
            return InvalidBasket();

        var offers = await vouchers.GetAvailableAsync(context, cancellationToken);
        return Ok(new
        {
            eligible = offers.Eligible.Select(OfferJson),
            ineligible = offers.Ineligible.Select(OfferJson),
            loginRequired = offers.LoginRequired.Select(OfferJson)
        });
    }

    [HttpPost("Preview")]
    public async Task<IActionResult> Preview([FromBody] VoucherBasketRequest? input, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseCustomerCheckout", false))
            return NotFound();

        var context = await BasketAsync(input, cancellationToken);
        if (context is null)
            return InvalidBasket();

        var evaluation = await vouchers.EvaluateAsync(input!.Code, context, cancellationToken);
        if (!evaluation.Ok)
            return Conflict(new { code = evaluation.Error, evaluation.Message, missingAmount = Amount(evaluation.MissingAmount) });

        return Ok(new
        {
            ok = true,
            code = VoucherService.NormalizeCode(input.Code),
            discount = Amount(evaluation.Discount),
            subtotal = Amount(context.Subtotal),
            total = Amount(context.Subtotal + (context.ShippingFee ?? 0) - (evaluation.Discount ?? 0)),
            evaluation.Message
        });
    }

    private async Task<VoucherContext?> BasketAsync(VoucherBasketRequest? input, CancellationToken cancellationToken)
    {
        if (input is null || !ModelState.IsValid || input.Items is not { Count: > 0 and <= 150 } ||
            input.Items.Any(item => item is null || item.VariantId <= 0 || item.Quantity <= 0))
            return null;

        var shipping = DeliveryCatalog.ShippingOptions.FirstOrDefault(option => option.Code == input.ShippingMethodCode);
        if (input.ShippingMethodCode is not null && shipping is null)
            return null;

        var payment = input.PaymentMethod ?? OrderPaymentMethods.Cod;
        if (payment is not (OrderPaymentMethods.Cod or OrderPaymentMethods.ZaloPay))
            return null;

        if (input.Items.GroupBy(item => item.VariantId).Any(group => group.Sum(item => (long)item.Quantity) > int.MaxValue))
            return null;

        var customerId = User.IsInRole(CustomerAccountDefaults.Role) ? users.GetUserId(User) : null;
        var phone = PhoneNumber.Normalize(input.Phone);
        try
        {
            var quote = await pricing.GetCheckoutQuoteAsync(input.Items.Select(item =>
                new PromotionQuoteRequestLine(item.VariantId, item.Quantity)), customerId, phone,
                clock.GetUtcNow().UtcDateTime, cancellationToken);
            return DatabaseMoney.IsWholeVnd(quote.Subtotal)
                ? new VoucherContext(customerId, phone, quote.Subtotal, shipping?.Fee, payment) : null;
        }
        catch (Exception error) when (error is InsufficientStockException or ArgumentException)
        {
            return null;
        }
    }

    private IActionResult InvalidBasket() =>
        BadRequest(new { code = "voucher_cart_unavailable", message = "Vui lòng kiểm tra lại sản phẩm, số lượng và phương thức giao hàng." });

    private static string? Amount(decimal? value) => value?.ToString("0", CultureInfo.InvariantCulture);

    private static object OfferJson(VoucherOffer offer) => new
    {
        offer.Code, offer.Name, offer.DiscountType, offer.Badge, offer.Summary, offer.ExpiresAt,
        discount = Amount(offer.Discount), missingAmount = Amount(offer.MissingAmount),
        offer.ProgressPercent, offer.RequiresLogin
    };

    public sealed record VoucherBasketItem(int VariantId, int Quantity);

    public sealed record VoucherBasketRequest(
        IReadOnlyList<VoucherBasketItem> Items,
        [StringLength(32)] string? Code,
        [StringLength(24)] string? ShippingMethodCode,
        [StringLength(10)] string? PaymentMethod,
        [StringLength(25)] string? Phone);
}
