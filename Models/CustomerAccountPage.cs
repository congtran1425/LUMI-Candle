using System.Globalization;
using LUMI_Candle.Models.Database;

namespace LUMI_Candle.Models;

public sealed record CustomerAccountNavigation(string Name, int ActiveCount, string? Email = null, int WishlistCount = 0);

public sealed record CustomerAccountPage(CustomerAccountNavigation Navigation, string Email, string? Phone,
    string? Address, IReadOnlyDictionary<string, int> Counts, CustomerOrderCard? LatestOrder);

public sealed record CustomerOrdersPage(CustomerAccountNavigation Navigation, string? Status, string Query,
    int Page, int PageCount, IReadOnlyDictionary<string, int> Counts, IReadOnlyList<CustomerOrderCard> Orders);

public sealed record CustomerOrderDetailPage(CustomerAccountNavigation Navigation, CustomerOrderCard Order,
    string RecipientName, string Phone, string ShippingAddress, string? Note, string? ShippingMethodName);

public sealed record CustomerOrderReceipt(CustomerOrderCard Order, string RecipientName, string Phone,
    string? ShippingAddress, bool IsOwned);

public sealed record CustomerOrderCard(string OrderCode, DateTime OrderDate, string Status, decimal Subtotal,
    decimal? ShippingFee, decimal? TotalAmount, IReadOnlyList<CustomerOrderLine> Items,
    IReadOnlyList<CustomerOrderEvent> History, string? VoucherCode = null, decimal DiscountAmount = 0)
{
    public bool CanCancel => Status == OrderStatuses.Pending;
    public bool CanReorder => Status is OrderStatuses.Completed or OrderStatuses.Cancelled;
    public bool CanReview => Items.Any(item => item.CanReview);
    public CustomerOrderLine? ReviewTarget => Items.Count(item => item.CanReview) == 1
        ? Items.First(item => item.CanReview) : null;
    public DateTime LastUpdated => History.FirstOrDefault()?.ChangedAt ?? OrderDate;
}

public sealed record CustomerOrderLine(string ProductName, string VariantName, int Quantity, decimal LineTotal, string? Image,
    decimal? OriginalUnitPrice = null, string? PromotionName = null,
    int ProductId = 0, int OrderItemId = 0, bool CanReview = false, string? Availability = null);

public sealed record CustomerOrderEvent(string Status, DateTime ChangedAt, string Message);

public static class CustomerOrderDisplay
{
    private static readonly CultureInfo Vietnam = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static string Money(decimal amount) => amount.ToString("N0", Vietnam) + "đ";

    public static string Date(DateTime utc) => utc.Add(VietnamOffset).ToString("dd/MM/yyyy", Vietnam);

    public static string Time(DateTime utc) => utc.Add(VietnamOffset).ToString("HH:mm", Vietnam);

    public static string DateTime(DateTime utc) => Time(utc) + " · " + Date(utc);
}
