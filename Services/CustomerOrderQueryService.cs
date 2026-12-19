using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed class CustomerOrderQueryService(ApplicationDbContext db, ProductImageStore images)
{
    private const int PageSize = 10;

    public async Task<CustomerAccountNavigation> GetNavigationAsync(string userId, CancellationToken cancellationToken = default)
    {
        var contact = await FindContactAsync(userId, cancellationToken);
        return Navigation(contact, await CountAsync(OrdersFor(userId), cancellationToken));
    }

    public async Task<CustomerAccountPage> GetAccountAsync(string userId, CancellationToken cancellationToken = default)
    {
        var contact = await FindContactAsync(userId, cancellationToken);
        var orders = OrdersFor(userId);
        var counts = await CountAsync(orders, cancellationToken);
        var latest = await IncludeContents(NewestFirst(orders.Where(order =>
                order.Status == OrderStatuses.Processing || order.Status == OrderStatuses.Shipping)))
            .FirstOrDefaultAsync(cancellationToken);

        return new CustomerAccountPage(Navigation(contact, counts), contact?.Email ?? string.Empty, contact?.Phone,
            contact?.Address, counts, latest is null ? null : Card(latest));
    }

    public async Task<CustomerOrdersPage> GetOrdersAsync(string userId, string? status, string? query, int page,
        CancellationToken cancellationToken = default)
    {
        var contact = await FindContactAsync(userId, cancellationToken);
        var orders = OrdersFor(userId);
        var counts = await CountAsync(orders, cancellationToken);
        var navigation = Navigation(contact, counts);

        status = status?.Trim().ToLowerInvariant();
        if (status is not null && !OrderStatuses.All.Contains(status, StringComparer.Ordinal))
            status = null;

        var keyword = query?.Trim() ?? string.Empty;
        if (keyword.Length > 0)
        {
            keyword = keyword[..Math.Min(keyword.Length, 120)];
            orders = orders.Where(order =>
                EF.Functions.Collate(order.OrderCode, "Latin1_General_100_CI_AI").Contains(keyword) ||
                order.Items.Any(item =>
                    EF.Functions.Collate(item.ProductNameSnapshot, "Latin1_General_100_CI_AI").Contains(keyword)));
        }

        if (status is not null) orders = orders.Where(order => order.Status == status);

        var total = keyword.Length == 0
            ? status is null ? counts.Values.Sum() : counts.GetValueOrDefault(status)
            : await orders.CountAsync(cancellationToken);
        var pageCount = Math.Max(1, (int)Math.Ceiling((double)total / PageSize));
        page = Math.Clamp(page, 1, pageCount);
        var pageOrders = total == 0
            ? []
            : await IncludeContents(NewestFirst(orders).Skip((page - 1) * PageSize).Take(PageSize))
                .ToListAsync(cancellationToken);

        return new CustomerOrdersPage(navigation, status, keyword, page, pageCount, counts, pageOrders.Select(Card).ToArray());
    }

    public async Task<CustomerOrderDetailPage?> GetDetailAsync(string userId, string orderCode,
        CancellationToken cancellationToken = default)
    {
        if (!ValidCode(orderCode)) return null;

        var order = await IncludeContents(OrdersFor(userId)).SingleOrDefaultAsync(
            row => row.OrderCode == orderCode, cancellationToken);
        if (order is null) return null;

        return new CustomerOrderDetailPage(await GetNavigationAsync(userId, cancellationToken), Card(order),
            order.RecipientName, order.Phone, order.ShippingAddress, order.Note, order.ShippingMethodName);
    }

    public async Task<CustomerOrderReceipt?> GetReceiptAsync(string orderCode, string? userId, Guid? receiptRequestId,
        CancellationToken cancellationToken = default)
    {
        if (!ValidCode(orderCode) || (userId is null && receiptRequestId is null)) return null;

        var order = await IncludeContents(db.Orders.AsNoTracking()).SingleOrDefaultAsync(row =>
            row.OrderCode == orderCode && row.PaymentMethod == OrderPaymentMethods.Cod &&
            ((userId != null && row.CustomerUserId == userId) ||
             (receiptRequestId.HasValue && row.CustomerUserId == null && row.CheckoutRequestId == receiptRequestId.Value)),
            cancellationToken);
        if (order is null) return null;

        var isOwned = order.CustomerUserId is not null;
        return new CustomerOrderReceipt(Card(order), order.RecipientName, isOwned ? order.Phone : MaskPhone(order.Phone),
            isOwned ? order.ShippingAddress : null, isOwned);
    }

    private IQueryable<Order> OrdersFor(string userId) =>
        db.Orders.AsNoTracking().Where(order => order.CustomerUserId == userId && order.PaymentMethod == OrderPaymentMethods.Cod);

    private static bool ValidCode(string orderCode) => orderCode is { Length: > 0 and <= 50 };

    private static IOrderedQueryable<Order> NewestFirst(IQueryable<Order> orders) =>
        orders.OrderByDescending(order => order.OrderDate).ThenByDescending(order => order.OrderId);

    private static IQueryable<Order> IncludeContents(IQueryable<Order> orders) =>
        orders.Include(order => order.Items).ThenInclude(item => item.Variant).ThenInclude(variant => variant.Product)
            .Include(order => order.StatusHistories).AsSplitQuery();

    private static async Task<Dictionary<string, int>> CountAsync(IQueryable<Order> orders, CancellationToken cancellationToken) =>
        await orders.GroupBy(order => order.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Status, group => group.Count, cancellationToken);

    private static CustomerAccountNavigation Navigation(Contact? contact, IReadOnlyDictionary<string, int> counts) =>
        new(contact?.Name ?? "Khách hàng", counts.GetValueOrDefault(OrderStatuses.Pending) +
            counts.GetValueOrDefault(OrderStatuses.Processing) + counts.GetValueOrDefault(OrderStatuses.Shipping), contact?.Email);

    private Task<Contact?> FindContactAsync(string userId, CancellationToken cancellationToken) =>
        (from user in db.Users.AsNoTracking()
         where user.Id == userId
         join profile in db.CustomerProfiles.AsNoTracking() on user.Id equals profile.UserId into profiles
         from profile in profiles.DefaultIfEmpty()
         select new Contact(
             profile != null && profile.FullName != "" ? profile.FullName : user.DisplayName,
             user.Email,
             profile != null ? profile.Phone : null,
             profile != null ? profile.ShippingAddress : null))
        .SingleOrDefaultAsync(cancellationToken);

    private CustomerOrderCard Card(Order order) =>
        new(order.OrderCode, order.OrderDate, order.Status, order.Subtotal, order.ShippingFee, order.TotalAmount,
            order.Items.OrderBy(item => item.OrderItemId).Select(item => new CustomerOrderLine(item.ProductNameSnapshot,
                item.VariantNameSnapshot, item.Quantity, item.LineTotal,
                images.ResolveVariant(item.Variant.Product.SKU, item.Variant) ?? images.Resolve(item.Variant.Product.ImagePath),
                item.OriginalUnitPrice, item.PromotionNameSnapshot))
                .ToArray(),
            order.StatusHistories.OrderByDescending(entry => entry.ChangedAt).ThenByDescending(entry => entry.HistoryId)
                .Select(entry => new CustomerOrderEvent(entry.NewStatus, entry.ChangedAt, EventMessage(entry))).ToArray(),
            order.VoucherCode, order.DiscountAmount);

    private static string EventMessage(OrderStatusHistory entry) => entry.NewStatus switch
    {
        OrderStatuses.Pending => "Đặt hàng thành công, thanh toán khi nhận hàng (COD).",
        OrderStatuses.Processing => "LUMI đã xác nhận đơn và đang đóng gói nến cho bạn.",
        OrderStatuses.Shipping => "LUMI đã gửi hàng cho đơn vị vận chuyển.",
        OrderStatuses.Completed => "Đơn đã được giao thành công.",
        OrderStatuses.Cancelled when entry.Note == OrderService.CustomerCancelledNote => "Bạn đã hủy đơn.",
        OrderStatuses.Cancelled => "LUMI đã hủy đơn. Liên hệ LUMI nếu cần hỗ trợ.",
        _ => string.Empty
    };

    private static string MaskPhone(string phone) =>
        PhoneNumber.Normalize(phone) is { } normalized ? normalized[..4] + "***" + normalized[^3..] : "***";

    private sealed record Contact(string Name, string? Email, string? Phone, string? Address);
}
