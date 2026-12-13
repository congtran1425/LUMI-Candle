namespace LUMI_Candle.Models;

public sealed record AdminAnalyticsTotals(int Orders, int Completed, decimal Revenue)
{
    public decimal? AverageOrderValue => Completed > 0 ? Revenue / Completed : null;
}

public sealed record AdminAnalyticsDay(DateOnly Date, DateOnly PreviousDate,
    decimal Revenue, decimal PreviousRevenue, int Orders, int PreviousOrders);

public sealed record AdminAnalyticsProduct(int Id, string Sku, string Name, string? Image,
    int Units, decimal Merchandise);

public sealed record AdminAnalyticsPage(
    int PeriodDays,
    DateOnly StartDate,
    DateOnly EndDate,
    AdminAnalyticsTotals Current,
    AdminAnalyticsTotals Previous,
    IReadOnlyList<AdminAnalyticsDay> Trend,
    IReadOnlyDictionary<string, int> StatusCounts,
    IReadOnlyList<AdminAnalyticsProduct> Products)
{
    public static IReadOnlyList<int> Periods { get; } = [7, 30, 90];
}
