using System.Globalization;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record AdminDashboardOrder(string OrderCode, string RecipientName, DateTime OrderDate,
    string Subtotal, string? TotalAmount, string Status);

public sealed record AdminDashboard(int ProductCount, int OrderCount, string Revenue, int Year,
    IReadOnlyDictionary<string, int> StatusCounts, IReadOnlyList<string> MonthlyRevenue,
    IReadOnlyList<AdminDashboardOrder> RecentOrders);

public sealed class AdminDashboardQueryService(ApplicationDbContext db, TimeProvider clock)
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<AdminDashboard> GetAsync(CancellationToken cancellationToken)
    {
        var year = clock.GetUtcNow().ToOffset(VietnamOffset).Year;
        var start = new DateTimeOffset(year, 1, 1, 0, 0, 0, VietnamOffset);
        var startUtc = start.UtcDateTime;
        var endUtc = start.AddYears(1).UtcDateTime;

        var productCount = await db.Products.CountAsync(cancellationToken);
        var statusGroups = await db.Orders.GroupBy(order => order.Status)
            .Select(group => new
            {
                Status = group.Key,
                Count = group.Count(),
                Total = group.Sum(order => order.TotalAmount) ?? 0
            }).ToListAsync(cancellationToken);
        var revenue = statusGroups.SingleOrDefault(group => group.Status == OrderStatuses.Completed)?.Total ?? 0;
        var monthlyRevenue = await db.Orders
            .Where(order => order.Status == OrderStatuses.Completed && order.OrderDate >= startUtc && order.OrderDate < endUtc)
            .GroupBy(order => order.OrderDate.AddHours(VietnamOffset.TotalHours).Month)
            .Select(group => new { Month = group.Key, Total = group.Sum(order => order.TotalAmount) ?? 0 })
            .ToDictionaryAsync(x => x.Month, x => x.Total, cancellationToken);

        var recent = await db.Orders.AsNoTracking().OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.OrderId)
            .Take(5).Select(x => new { x.OrderCode, x.RecipientName, x.OrderDate, x.Subtotal, x.TotalAmount, x.Status })
            .ToListAsync(cancellationToken);
        var recentOrders = recent.Select(x => new AdminDashboardOrder(x.OrderCode, x.RecipientName,
            DateTime.SpecifyKind(x.OrderDate, DateTimeKind.Utc), Money(x.Subtotal),
            x.TotalAmount is decimal amount ? Money(amount) : null, x.Status)).ToArray();

        return new AdminDashboard(productCount, statusGroups.Sum(x => x.Count), Money(revenue), year,
            statusGroups.ToDictionary(x => x.Status, x => x.Count),
            Enumerable.Range(1, 12).Select(month => Money(monthlyRevenue.GetValueOrDefault(month))).ToArray(),
            recentOrders);
    }

    private static string Money(decimal amount) => amount.ToString("0", CultureInfo.InvariantCulture);
}
