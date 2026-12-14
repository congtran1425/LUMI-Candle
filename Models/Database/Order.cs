namespace LUMI_Candle.Models.Database;

public static class OrderStatuses
{
    public const string Pending = "pending";
    public const string Processing = "processing";
    public const string Shipping = "shipping";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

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
    public string ShippingAddress { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; }
    public string PaymentMethod { get; set; } = "COD";
    public string Status { get; set; } = OrderStatuses.Pending;
    public decimal Subtotal { get; set; }
    public decimal? ShippingFee { get; set; }
    public decimal? TotalAmount { get; set; }
    public string? Note { get; set; }
    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public ICollection<OrderStatusHistory> StatusHistories { get; set; } = new List<OrderStatusHistory>();
}
