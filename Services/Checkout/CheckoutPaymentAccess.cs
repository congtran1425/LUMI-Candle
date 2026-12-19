using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace LUMI_Candle.Services.Checkout;

public sealed class CheckoutPaymentAccess(IDataProtectionProvider protection)
{
    private readonly ITimeLimitedDataProtector protector = protection.CreateProtector("LUMI.Checkout.ZaloPay.v1").ToTimeLimitedDataProtector();
    private readonly ITimeLimitedDataProtector receiptProtector = protection.CreateProtector("LUMI.Checkout.Receipt.v1").ToTimeLimitedDataProtector();

    public string CreateKey(Guid requestId) => Protect(protector, requestId);

    public Guid? ReadKey(string? key) => Read(protector, key);

    public string CreateReceiptKey(Guid requestId) => Protect(receiptProtector, requestId);

    public Guid? ReadReceiptKey(string? key) => Read(receiptProtector, key);

    private static string Protect(ITimeLimitedDataProtector protector, Guid requestId) =>
        protector.Protect(requestId.ToString("N"), TimeSpan.FromDays(2));

    private static Guid? Read(ITimeLimitedDataProtector protector, string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 512)
            return null;

        try
        {
            return Guid.TryParseExact(protector.Unprotect(key), "N", out var requestId) ? requestId : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

public sealed record CheckoutPaymentDetails(string OrderCode, decimal Amount, string State,
    DateTime ExpiresAt, bool CanPay, bool HasQr, bool HasProviderQr, string? OrderUrl,
    string? VoucherCode = null, decimal DiscountAmount = 0);
