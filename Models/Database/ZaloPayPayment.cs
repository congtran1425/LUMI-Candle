namespace LUMI_Candle.Models.Database;

public static class OrderPaymentMethods
{
    public const string Cod = "COD";
    public const string ZaloPay = "ZALOPAY";
}

public static class ZaloPayPaymentStates
{
    public const string Pending = "pending";
    public const string Paid = "paid";
    public const string Expired = "expired";
    public const string Review = "review";
}

public sealed class ZaloPayPayment
{
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public string AppTransactionId { get; set; } = string.Empty;
    public string State { get; set; } = ZaloPayPaymentStates.Pending;
    public string? QrCode { get; set; }
    public string? OrderUrl { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime NextQueryAt { get; set; }
    public long? ProviderTransactionId { get; set; }
    public DateTime? PaidAt { get; set; }
}
