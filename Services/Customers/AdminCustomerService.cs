using System.Globalization;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Customers;

public sealed record AdminCustomerStatistics(int Total, int NewLast30Days, int Purchased, int Locked);

public sealed record AdminCustomerListItem(
    string Id, string Name, string? Email, string? MaskedPhone, int OrderCount,
    decimal TotalSpent, DateTime? LastOrderDate, bool IsLocked)
{
    public string TotalSpentText => TotalSpent.ToString("0", CultureInfo.InvariantCulture);
}

public sealed record AdminCustomerPage(
    IReadOnlyList<AdminCustomerListItem> Customers, AdminCustomerStatistics Stats,
    IReadOnlyDictionary<string, int> TabCounts, int TotalCount, int Page, int PageCount, int PageSize);

public sealed record AdminCustomerRecentOrder(
    int OrderId, string OrderCode, DateTime Date, string Status, string StatusLabel, decimal? TotalAmount)
{
    public string? TotalAmountText => TotalAmount?.ToString("0", CultureInfo.InvariantCulture);
}

public sealed record AdminCustomerDetail(
    string Id, string Name, DateTime CreatedAt, string? Email, string? Phone, string? Address,
    DateTime? LastSignInAt, int OrderCount, decimal TotalSpent, int CompletedCount, int CancelledCount,
    bool IsLocked, DateTime? LockedAt, string? LockReason, string? LockedBy,
    IReadOnlyList<AdminCustomerRecentOrder> RecentOrders)
{
    public string TotalSpentText => TotalSpent.ToString("0", CultureInfo.InvariantCulture);
}

public enum AdminCustomerLockResult { Updated, Missing, Forbidden, InvalidReason, Conflict }

public sealed class AdminCustomerService(
    ApplicationDbContext db,
    UserManager<CustomerUser> users,
    TimeProvider clock,
    ILogger<AdminCustomerService> logger)
{
    private const int PageSize = 20;
    private const string SearchCollation = "Latin1_General_100_CI_AI";

    public async Task<AdminCustomerPage> GetPageAsync(
        string? tab, string? query, string? sort, int page, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var recentCutoff = now.AddDays(-30).UtcDateTime;
        var all = CustomerRows(now);
        var stats = await GetStatsAsync(all, recentCutoff, cancellationToken);
        var matches = all;
        var matchingStats = stats;
        var keyword = (query ?? "").Trim();
        if (keyword.Length > 0)
        {
            keyword = keyword[..Math.Min(keyword.Length, 120)];
            var phoneQuery = PhoneNumber.Normalize(keyword) ?? (keyword.All(char.IsAsciiDigit) ? keyword : null);
            matches = all.Where(customer => EF.Functions.Collate(customer.Name, SearchCollation).Contains(keyword)
                || EF.Functions.Collate(customer.DisplayName, SearchCollation).Contains(keyword)
                || (customer.Email != null && EF.Functions.Collate(customer.Email, SearchCollation).Contains(keyword))
                || (phoneQuery != null && customer.SearchPhone != null && customer.SearchPhone.Contains(phoneQuery)));
            matchingStats = await GetStatsAsync(matches, recentCutoff, cancellationToken);
        }

        var tabCounts = new Dictionary<string, int>
        {
            ["all"] = matchingStats.Total,
            ["purchased"] = matchingStats.Purchased,
            ["notPurchased"] = matchingStats.Total - matchingStats.Purchased,
            ["locked"] = matchingStats.Locked
        };
        var total = tabCounts.GetValueOrDefault(tab ?? "all", matchingStats.Total);
        var filtered = tab switch
        {
            "purchased" => matches.Where(customer => customer.CompletedCount > 0),
            "notPurchased" => matches.Where(customer => customer.CompletedCount == 0),
            "locked" => matches.Where(customer => customer.IsLocked),
            _ => matches
        };
        var ordered = sort switch
        {
            "spending" => filtered.OrderByDescending(customer => customer.TotalSpent),
            "orders" => filtered.OrderByDescending(customer => customer.OrderCount),
            "lastOrder" => filtered.OrderByDescending(customer => customer.LastOrderDate),
            _ => filtered.OrderByDescending(customer => customer.CreatedAt)
        };
        var pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        var pageNumber = Math.Clamp(page, 1, pageCount);
        var rows = await ordered.ThenBy(customer => customer.Id)
            .Skip((pageNumber - 1) * PageSize).Take(PageSize)
            .Select(customer => new
            {
                customer.Id, customer.Name, customer.Email, customer.Phone, customer.OrderCount,
                customer.TotalSpent, customer.LastOrderDate, customer.IsLocked
            }).ToListAsync(cancellationToken);

        var customers = rows.Select(customer => new AdminCustomerListItem(
            customer.Id, customer.Name, customer.Email, MaskPhone(customer.Phone), customer.OrderCount,
            customer.TotalSpent, Utc(customer.LastOrderDate), customer.IsLocked)).ToArray();
        return new AdminCustomerPage(customers, stats, tabCounts, total, pageNumber, pageCount, PageSize);
    }

    public async Task<AdminCustomerDetail?> GetDetailAsync(string id, CancellationToken cancellationToken)
    {
        var customer = await CustomerRows(clock.GetUtcNow())
            .SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (customer is null)
            return null;

        var orders = await RealOrders().Where(order => order.CustomerUserId == id)
            .OrderByDescending(order => order.OrderDate).ThenByDescending(order => order.OrderId)
            .Take(5).Select(order => new { order.OrderId, order.OrderCode, order.OrderDate, order.Status, order.TotalAmount })
            .ToListAsync(cancellationToken);
        var recentOrders = orders.Select(order => new AdminCustomerRecentOrder(
            order.OrderId, order.OrderCode, DateTime.SpecifyKind(order.OrderDate, DateTimeKind.Utc),
            order.Status, OrderStatuses.Label(order.Status), order.TotalAmount)).ToArray();
        var lockedBy = customer.LockedByUserId is null ? null : await db.Users.AsNoTracking()
            .Where(user => user.Id == customer.LockedByUserId)
            .Select(user => user.DisplayName).SingleOrDefaultAsync(cancellationToken);

        return new AdminCustomerDetail(
            customer.Id, customer.Name, DateTime.SpecifyKind(customer.CreatedAt, DateTimeKind.Utc), customer.Email,
            customer.Phone, customer.Address, Utc(customer.LastSignInAt), customer.OrderCount, customer.TotalSpent,
            customer.CompletedCount, customer.CancelledCount, customer.IsLocked, Utc(customer.LockedAt),
            customer.LockReason, lockedBy, recentOrders);
    }

    public async Task<AdminCustomerLockResult> SetLockAsync(
        string id, string? adminId, bool locked, string? reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(adminId) || id == adminId)
            return AdminCustomerLockResult.Forbidden;

        reason = reason?.Trim();
        if (locked && (reason is null || reason.Length is < 5 or > 300))
            return AdminCustomerLockResult.InvalidReason;

        var user = await CustomerAccounts(db).SingleOrDefaultAsync(account => account.Id == id, cancellationToken);
        if (user is null)
            return AdminCustomerLockResult.Missing;

        var now = clock.GetUtcNow();
        if (locked ? user.LockedAt.HasValue : user.LockedAt is null &&
            (!user.LockoutEnabled || user.LockoutEnd is null || user.LockoutEnd <= now))
            return AdminCustomerLockResult.Conflict;

        if (locked)
        {
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.MaxValue;
            user.LockReason = reason;
            user.LockedAt = now.UtcDateTime;
            user.LockedByUserId = adminId;
        }
        else
        {
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
            user.LockReason = null;
            user.LockedAt = null;
            user.LockedByUserId = null;
        }

        // Identity persists the lock fields and the stamp together under its concurrency token.
        var result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
            return AdminCustomerLockResult.Conflict;

        logger.LogInformation("Admin {AdminId} set customer {CustomerId} locked={Locked} at {TimeUtc}",
            adminId, user.Id, locked, now);
        return AdminCustomerLockResult.Updated;
    }

    internal static IQueryable<CustomerUser> CustomerAccounts(ApplicationDbContext db)
    {
        var customerRole = CustomerAccountDefaults.Role.ToUpperInvariant();
        var adminRole = AdminAccessOptions.Role.ToUpperInvariant();
        var memberships = from membership in db.UserRoles
                          join role in db.Roles on membership.RoleId equals role.Id
                          select new { membership.UserId, role.NormalizedName };
        return db.Users.Where(user =>
            memberships.Any(membership => membership.UserId == user.Id && membership.NormalizedName == customerRole)
            && !memberships.Any(membership => membership.UserId == user.Id && membership.NormalizedName == adminRole));
    }

    private IQueryable<Order> RealOrders() =>
        db.Orders.AsNoTracking().Where(order => order.CustomerUserId != null && order.PaymentMethod == OrderPaymentMethods.Cod);

    private IQueryable<CustomerRow> CustomerRows(DateTimeOffset now)
    {
        var totals = RealOrders().GroupBy(order => order.CustomerUserId)
            .Select(group => new
            {
                UserId = group.Key,
                OrderCount = group.Count(),
                CompletedCount = group.Count(order => order.Status == OrderStatuses.Completed),
                CancelledCount = group.Count(order => order.Status == OrderStatuses.Cancelled),
                TotalSpent = group.Sum(order => order.Status == OrderStatuses.Completed ? order.TotalAmount ?? 0 : 0),
                LastOrderDate = group.Max(order => (DateTime?)order.OrderDate)
            });

        return from user in CustomerAccounts(db).AsNoTracking()
               join profile in db.CustomerProfiles.AsNoTracking() on user.Id equals profile.UserId into profiles
               from profile in profiles.DefaultIfEmpty()
               join total in totals on user.Id equals total.UserId into orderTotals
               from total in orderTotals.DefaultIfEmpty()
               select new CustomerRow
               {
                   Id = user.Id,
                   DisplayName = user.DisplayName,
                   Name = profile != null && profile.FullName != "" ? profile.FullName : user.DisplayName,
                   Email = user.Email,
                   Phone = profile.Phone ?? user.PhoneNumber,
                   SearchPhone = profile.PhoneNormalized ?? user.PhoneNumber,
                   Address = profile.ShippingAddress,
                   CreatedAt = user.CreatedAt,
                   LastSignInAt = user.LastSignInAt,
                   IsLocked = user.LockedAt != null || (user.LockoutEnabled && user.LockoutEnd > now),
                   LockedAt = user.LockedAt,
                   LockReason = user.LockReason,
                   LockedByUserId = user.LockedByUserId,
                   OrderCount = (int?)total.OrderCount ?? 0,
                   CompletedCount = (int?)total.CompletedCount ?? 0,
                   CancelledCount = (int?)total.CancelledCount ?? 0,
                   TotalSpent = (decimal?)total.TotalSpent ?? 0,
                   LastOrderDate = total.LastOrderDate
               };
    }

    private static async Task<AdminCustomerStatistics> GetStatsAsync(
        IQueryable<CustomerRow> customers, DateTime recentCutoff, CancellationToken cancellationToken) =>
        await customers.GroupBy(_ => 1).Select(group => new AdminCustomerStatistics(
            group.Count(), group.Count(customer => customer.CreatedAt >= recentCutoff),
            group.Count(customer => customer.CompletedCount > 0), group.Count(customer => customer.IsLocked)))
            .SingleOrDefaultAsync(cancellationToken) ?? new AdminCustomerStatistics(0, 0, 0, 0);

    private static DateTime? Utc(DateTime? date) => date.HasValue
        ? DateTime.SpecifyKind(date.Value, DateTimeKind.Utc) : null;

    private static string? MaskPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return null;

        var number = PhoneNumber.Normalize(phone) ?? new string(phone.Where(char.IsAsciiDigit).ToArray());
        return number.Length switch
        {
            10 => $"{number[..4]} {number[4..7]} ***",
            > 3 => number[..^3] + " ***",
            _ => "***"
        };
    }

    private sealed class CustomerRow
    {
        public required string Id { get; init; }
        public required string DisplayName { get; init; }
        public required string Name { get; init; }
        public string? Email { get; init; }
        public string? Phone { get; init; }
        public string? SearchPhone { get; init; }
        public string? Address { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime? LastSignInAt { get; init; }
        public bool IsLocked { get; init; }
        public DateTime? LockedAt { get; init; }
        public string? LockReason { get; init; }
        public string? LockedByUserId { get; init; }
        public int OrderCount { get; init; }
        public int CompletedCount { get; init; }
        public int CancelledCount { get; init; }
        public decimal TotalSpent { get; init; }
        public DateTime? LastOrderDate { get; init; }
    }
}
