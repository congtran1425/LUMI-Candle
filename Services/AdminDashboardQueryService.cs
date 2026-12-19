using System.Globalization;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services.Customers;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record AdminDashboardOrder(string OrderCode, string RecipientName, DateTime OrderDate,
    string Subtotal, string? TotalAmount, string Status);

public sealed record AdminDashboard(int ProductCount, int OrderCount, string Revenue, int Year,
    IReadOnlyDictionary<string, int> StatusCounts, IReadOnlyList<string> MonthlyRevenue,
    IReadOnlyList<AdminDashboardOrder> RecentOrders);

public sealed class AdminDashboardQueryService(ApplicationDbContext db, TimeProvider clock, ProductImageStore images)
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<AdminAnalyticsPage> GetAnalyticsAsync(int? requestedDays, CancellationToken cancellationToken)
    {
        var days = requestedDays is int period && AdminAnalyticsPage.Periods.Contains(period) ? period : 30;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(VietnamOffset).Date);
        var firstDay = today.AddDays(1 - days);
        var previousFirstDay = firstDay.AddDays(-days);
        var startUtc = AtVietnamMidnight(firstDay);
        var previousStartUtc = AtVietnamMidnight(previousFirstDay);
        var endUtc = AtVietnamMidnight(today.AddDays(1));

        var orderDays = await db.Orders.AsNoTracking()
            .Where(order => order.PaymentMethod == OrderPaymentMethods.Cod &&
                order.OrderDate >= previousStartUtc && order.OrderDate < endUtc)
            .GroupBy(order => new { Date = order.OrderDate.AddHours(VietnamOffset.TotalHours).Date, order.Status })
            .Select(group => new OrderDay(group.Key.Date, group.Key.Status, group.Count(),
                group.Sum(order => order.TotalAmount) ?? 0m,
                group.Count(order => order.CustomerUserId == null && order.Status != OrderStatuses.Cancelled)))
            .ToListAsync(cancellationToken);

        var current = orderDays.Where(day => DateOnly.FromDateTime(day.Date) >= firstDay).ToArray();
        var previous = orderDays.Where(day => DateOnly.FromDateTime(day.Date) < firstDay);
        var totalsByDay = orderDays.GroupBy(day => DateOnly.FromDateTime(day.Date))
            .ToDictionary(day => day.Key, day => Totals(day));
        var noOrders = new AdminAnalyticsTotals(0, 0, 0);
        var trend = Enumerable.Range(0, days).Select(offset =>
        {
            var date = firstDay.AddDays(offset);
            var previousDate = previousFirstDay.AddDays(offset);
            var currentDay = totalsByDay.GetValueOrDefault(date, noOrders);
            var previousDay = totalsByDay.GetValueOrDefault(previousDate, noOrders);
            return new AdminAnalyticsDay(date, previousDate, currentDay.Revenue, previousDay.Revenue,
                currentDay.Orders, previousDay.Orders);
        }).ToArray();

        var products = await db.OrderItems.AsNoTracking()
            .Where(item => item.Order.PaymentMethod == OrderPaymentMethods.Cod &&
                item.Order.Status == OrderStatuses.Completed &&
                item.Order.OrderDate >= startUtc && item.Order.OrderDate < endUtc)
            .GroupBy(item => new
            {
                item.Variant.ProductId,
                item.Variant.Product.SKU,
                item.Variant.Product.Name,
                item.Variant.Product.ImagePath
            })
            .Select(group => new
            {
                group.Key,
                Units = group.Sum(item => item.Quantity),
                Merchandise = group.Sum(item => item.LineTotal)
            })
            .OrderByDescending(product => product.Units)
            .ThenByDescending(product => product.Merchandise)
            .ThenBy(product => product.Key.ProductId)
            .Take(5)
            .ToListAsync(cancellationToken);

        var customers = await GetCustomerStatsAsync(startUtc, endUtc, current.Sum(day => day.GuestOrders), cancellationToken);
        var shipments = await GetPendingShipmentAsync(cancellationToken);

        return new AdminAnalyticsPage(days, firstDay, today, Totals(current), Totals(previous), trend,
            current.GroupBy(day => day.Status).ToDictionary(
                daysInStatus => daysInStatus.Key, daysInStatus => daysInStatus.Sum(day => day.Count)),
            products.Select(product => new AdminAnalyticsProduct(product.Key.ProductId, product.Key.SKU, product.Key.Name,
                images.Resolve(product.Key.ImagePath), product.Units, product.Merchandise)).ToArray(),
            customers, shipments);
    }

    private async Task<AdminCustomerStats> GetCustomerStatsAsync(DateTime startUtc, DateTime endUtc,
        int guestOrders, CancellationToken cancellationToken)
    {
        var accounts = AdminCustomerService.CustomerAccounts(db).AsNoTracking();
        var realOrders = db.Orders.AsNoTracking().Where(order => order.CustomerUserId != null &&
            order.PaymentMethod == OrderPaymentMethods.Cod);

        // Pre-aggregate by customer before joining the account directory. That keeps a
        // customer with multiple orders (or a customer with no orders) to one row.
        var orderFacts = realOrders.GroupBy(order => order.CustomerUserId)
            .Select(group => new
            {
                UserId = group.Key,
                Completed = group.Count(order => order.Status == OrderStatuses.Completed),
                CompletedBefore = group.Count(order => order.Status == OrderStatuses.Completed && order.OrderDate < startUtc),
                InPeriod = group.Count(order => order.Status != OrderStatuses.Cancelled &&
                    order.OrderDate >= startUtc && order.OrderDate < endUtc)
            });

        var accountFacts = from account in accounts
                           join facts in orderFacts on account.Id equals facts.UserId into totals
                           from facts in totals.DefaultIfEmpty()
                           select new
                           {
                               account.CreatedAt,
                               Completed = (int?)facts.Completed ?? 0,
                               CompletedBefore = (int?)facts.CompletedBefore ?? 0,
                               InPeriod = (int?)facts.InPeriod ?? 0
                           };
        var stats = await accountFacts.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(),
            NewCustomers = group.Count(account => account.CreatedAt >= startUtc && account.CreatedAt < endUtc),
            Purchased = group.Count(account => account.Completed > 0),
            Placed = group.Count(account => account.InPeriod > 0),
            Repeat = group.Count(account => account.InPeriod > 0 && account.CompletedBefore > 0)
        }).SingleOrDefaultAsync(cancellationToken);

        var spending = realOrders.Where(order => order.Status == OrderStatuses.Completed &&
                order.OrderDate >= startUtc && order.OrderDate < endUtc)
            .GroupBy(order => order.CustomerUserId)
            .Select(group => new { UserId = group.Key, TotalSpent = group.Sum(order => order.TotalAmount) ?? 0m });
        var top = await (from total in spending
                         join account in accounts on total.UserId equals account.Id
                         join profile in db.CustomerProfiles.AsNoTracking() on account.Id equals profile.UserId into profiles
                         from profile in profiles.DefaultIfEmpty()
                         orderby total.TotalSpent descending, account.Id
                         select new AdminAnalyticsCustomer(
                             profile != null && profile.FullName != "" ? profile.FullName : account.DisplayName,
                             total.TotalSpent))
            .Take(3).ToArrayAsync(cancellationToken);

        return new AdminCustomerStats(stats?.Total ?? 0, stats?.NewCustomers ?? 0, stats?.Purchased ?? 0,
            stats?.Placed ?? 0, stats?.Repeat ?? 0, guestOrders, top);
    }

    private async Task<AdminPendingShipment> GetPendingShipmentAsync(CancellationToken cancellationToken)
    {
        var openOrders = db.Orders.AsNoTracking().Where(order => order.PaymentMethod == OrderPaymentMethods.Cod &&
            OrderStatuses.Open.Contains(order.Status));

        // One grouped query for the table, the status breakdown and the quantity KPI,
        // including lines split by a promotion and products no longer offered for sale.
        var groups = await db.OrderItems.AsNoTracking()
            .Where(item => item.Order.PaymentMethod == OrderPaymentMethods.Cod && OrderStatuses.Open.Contains(item.Order.Status))
            .GroupBy(item => new
            {
                item.VariantId,
                item.Order.Status,
                ProductName = item.Variant.Product.Name,
                item.Variant.Product.SKU,
                VariantName = item.Variant.Name,
                item.Variant.Stock,
                item.Variant.ImagePath,
                item.Variant.UpdatedAt,
                ProductImage = item.Variant.Product.ImagePath
            })
            .Select(group => new { group.Key, Quantity = group.Sum(item => (long)item.Quantity) })
            .ToListAsync(cancellationToken);

        var products = groups.GroupBy(row => new
        {
            row.Key.VariantId,
            row.Key.ProductName,
            row.Key.SKU,
            row.Key.VariantName,
            row.Key.Stock,
            row.Key.ImagePath,
            row.Key.UpdatedAt,
            row.Key.ProductImage
        }).Select(group =>
        {
            var quantities = new AdminShipmentQuantities(
                group.Where(row => row.Key.Status == OrderStatuses.Pending).Sum(row => row.Quantity),
                group.Where(row => row.Key.Status == OrderStatuses.Processing).Sum(row => row.Quantity),
                group.Where(row => row.Key.Status == OrderStatuses.Shipping).Sum(row => row.Quantity));
            var image = images.ResolveVariant(group.Key.SKU, group.Key.VariantName, group.Key.ImagePath, group.Key.UpdatedAt)
                ?? images.Resolve(group.Key.ProductImage);
            return new AdminPendingShipmentVariant(group.Key.VariantId, group.Key.ProductName, group.Key.VariantName,
                image, group.Key.Stock, quantities);
        }).OrderByDescending(product => product.Quantities.Total).ThenBy(product => product.VariantId).ToArray();

        var totalQuantities = new AdminShipmentQuantities(products.Sum(row => row.Quantities.Pending),
            products.Sum(row => row.Quantities.Processing), products.Sum(row => row.Quantities.Shipping));
        var orderCount = await openOrders.CountAsync(cancellationToken);
        return new AdminPendingShipment(orderCount, totalQuantities, products.Take(8).ToArray(),
            Math.Max(0, products.Length - 8));
    }

    private static DateTime AtVietnamMidnight(DateOnly date) =>
        new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), VietnamOffset).UtcDateTime;

    private static AdminAnalyticsTotals Totals(IEnumerable<OrderDay> days)
    {
        var orders = 0;
        var completed = 0;
        var revenue = 0m;
        foreach (var day in days)
        {
            orders += day.Count;
            if (day.Status == OrderStatuses.Completed)
            {
                completed += day.Count;
                revenue += day.Total;
            }
        }
        return new AdminAnalyticsTotals(orders, completed, revenue);
    }

    private sealed record OrderDay(DateTime Date, string Status, int Count, decimal Total, int GuestOrders);

    public async Task<AdminDashboard> GetAsync(CancellationToken cancellationToken)
    {
        var year = clock.GetUtcNow().ToOffset(VietnamOffset).Year;
        var start = new DateTimeOffset(year, 1, 1, 0, 0, 0, VietnamOffset);
        var startUtc = start.UtcDateTime;
        var endUtc = start.AddYears(1).UtcDateTime;

        var productCount = await db.Products.CountAsync(cancellationToken);
        var salesOrders = db.Orders.Where(order => order.PaymentMethod == OrderPaymentMethods.Cod);
        var statusGroups = await salesOrders.GroupBy(order => order.Status)
            .Select(group => new
            {
                Status = group.Key,
                Count = group.Count(),
                Total = group.Sum(order => order.TotalAmount) ?? 0
            }).ToListAsync(cancellationToken);
        var revenue = statusGroups.SingleOrDefault(group => group.Status == OrderStatuses.Completed)?.Total ?? 0;
        var monthlyRevenue = await salesOrders
            .Where(order => order.Status == OrderStatuses.Completed && order.OrderDate >= startUtc && order.OrderDate < endUtc)
            .GroupBy(order => order.OrderDate.AddHours(VietnamOffset.TotalHours).Month)
            .Select(group => new { Month = group.Key, Total = group.Sum(order => order.TotalAmount) ?? 0 })
            .ToDictionaryAsync(x => x.Month, x => x.Total, cancellationToken);

        var recent = await salesOrders.AsNoTracking().OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.OrderId)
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
