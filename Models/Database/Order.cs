namespace LUMI_Candle.Models.Database;

public static class OrderStatuses
{
    public const string Pending = "pending";
    public const string Processing = "processing";
    public const string Shipping = "shipping";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(
        new[] { Pending, Processing, Shipping, Completed, Cancelled });

    public static IReadOnlyList<string> Open { get; } = Array.AsReadOnly(
        new[] { Pending, Processing, Shipping });

    public static IReadOnlyList<string> Progress { get; } = Array.AsReadOnly(
        new[] { Pending, Processing, Shipping, Completed });

    public static string Label(string status) => status switch
    {
        Pending => "Chờ xác nhận",
        Processing => "Đang xử lý",
        Shipping => "Đang giao",
        Completed => "Đã hoàn thành",
        Cancelled => "Đã hủy",
        _ => "Chưa rõ trạng thái"
    };

    public static IReadOnlyList<string> AllowedTransitions(Order order) =>
        AllowedTransitions(order.Status, order.PaymentMethod);

    public static IReadOnlyList<string> AllowedTransitions(string status, string paymentMethod) =>
        paymentMethod == OrderPaymentMethods.ZaloPay ? [] : AllowedTransitions(status);

    public static IReadOnlyList<string> AllowedTransitions(string status) => status switch
    {
        Pending => [Processing, Cancelled],
        Processing => [Shipping, Cancelled],
        Shipping => [Completed],
        _ => []
    };
}

public sealed class Order
{
    public int OrderId { get; set; }
    public string OrderCode { get; set; } = string.Empty;
    public Guid CheckoutRequestId { get; set; }
    public string? CustomerUserId { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? PhoneNormalized { get; set; }
    public string ShippingAddress { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; }
    public string? RecipientEmail { get; set; }
    public string? ShippingMethodCode { get; set; }
    public string? ShippingMethodName { get; set; }
    public string PaymentMethod { get; set; } = OrderPaymentMethods.Cod;
    public ZaloPayPayment? ZaloPayPayment { get; set; }
    public string Status { get; set; } = OrderStatuses.Pending;
    public decimal Subtotal { get; set; }
    public decimal? ShippingFee { get; set; }
    public decimal? TotalAmount { get; set; }
    public string? VoucherCode { get; set; }
    public decimal DiscountAmount { get; set; }
    public VoucherRedemption? VoucherRedemption { get; set; }
    public string? Note { get; set; }
    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public ICollection<OrderStatusHistory> StatusHistories { get; set; } = new List<OrderStatusHistory>();
}
