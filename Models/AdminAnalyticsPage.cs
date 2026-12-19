namespace LUMI_Candle.Models;

public sealed record AdminAnalyticsTotals(int Orders, int Completed, decimal Revenue)
{
    public decimal? AverageOrderValue => Completed > 0 ? Revenue / Completed : null;
}

public sealed record AdminAnalyticsDay(DateOnly Date, DateOnly PreviousDate,
    decimal Revenue, decimal PreviousRevenue, int Orders, int PreviousOrders);

public sealed record AdminAnalyticsProduct(int Id, string Sku, string Name, string? Image,
    int Units, decimal Merchandise);

public sealed record AdminShipmentQuantities(long Pending, long Processing, long Shipping)
{
    public long Total => Pending + Processing + Shipping;
}

public sealed record AdminPendingShipmentVariant(
    int VariantId, string ProductName, string VariantName, string? Image, int Stock,
    AdminShipmentQuantities Quantities)
{
    public bool IsLowStock => Stock <= 5;
}

public sealed record AdminPendingShipment(
    int OrderCount, AdminShipmentQuantities Quantities,
    IReadOnlyList<AdminPendingShipmentVariant> Products, int RemainingProducts);

public sealed record AdminAnalyticsCustomer(string Name, decimal TotalSpent);

public sealed record AdminCustomerStats(
    int Total, int NewCustomers, int Purchased, int Placed, int Repeat,
    int GuestOrders, IReadOnlyList<AdminAnalyticsCustomer> TopCustomers)
{
    public int FirstTime => Placed - Repeat;
}

public sealed record AdminAnalyticsPage(
    int PeriodDays,
    DateOnly StartDate,
    DateOnly EndDate,
    AdminAnalyticsTotals Current,
    AdminAnalyticsTotals Previous,
    IReadOnlyList<AdminAnalyticsDay> Trend,
    IReadOnlyDictionary<string, int> StatusCounts,
    IReadOnlyList<AdminAnalyticsProduct> Products,
    AdminCustomerStats Customers,
    AdminPendingShipment PendingShipment)
{
    public static IReadOnlyList<int> Periods { get; } = [7, 30, 90];
}
