using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record AdminOrderListItem(
    int OrderId,
    string OrderCode,
    string RecipientName,
    DateTime OrderDate,
    int ItemCount,
    decimal Subtotal,
    decimal? ShippingFee,
    decimal? TotalAmount,
    string PaymentMethod,
    string Status,
    IReadOnlyList<string> AllowedTransitions,
    string? PaymentState = null,
    long? VariantQuantity = null);

public sealed record AdminOrderItemDetail(
    string ProductName,
    string ProductSKU,
    string VariantName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal,
    decimal? OriginalUnitPrice = null,
    string? PromotionName = null);

public sealed record AdminOrderHistoryDetail(
    string? OldStatus,
    string NewStatus,
    DateTime ChangedAt,
    string? Note);

public sealed record AdminOrderDetail(
    int OrderId,
    string OrderCode,
    string RecipientName,
    string Phone,
    string ShippingAddress,
    DateTime OrderDate,
    string PaymentMethod,
    string Status,
    decimal Subtotal,
    decimal? ShippingFee,
    decimal? TotalAmount,
    string? Note,
    IReadOnlyList<string> AllowedTransitions,
    IReadOnlyList<AdminOrderItemDetail> Items,
    IReadOnlyList<AdminOrderHistoryDetail> StatusHistory,
    string? ShippingMethodName = null,
    string? RecipientEmail = null,
    string? PaymentState = null,
    string? VoucherCode = null,
    decimal DiscountAmount = 0)
{
    public string DiscountAmountText => DiscountAmount.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    public string SubtotalText => Subtotal.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    public string? ShippingFeeText => ShippingFee?.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    public string? TotalAmountText => TotalAmount?.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record AdminOrderVariantFilter(
    int VariantId, string ProductName, string VariantName, string? Image, int Stock);

public sealed record AdminOrderQuantitySummary(
    long TotalQuantity, long? VariantQuantity, IReadOnlyDictionary<string, long> VariantStatusQuantities);

public sealed record AdminOrderPage(
    int Page,
    int PageSize,
    int PageCount,
    int TotalCount,
    IReadOnlyDictionary<string, int> StatusCounts,
    IReadOnlyList<AdminOrderListItem> Orders,
    AdminOrderQuantitySummary? Summary = null,
    AdminOrderVariantFilter? Variant = null);

public interface IAdminOrderQueryService
{
    Task<IReadOnlyList<AdminOrderListItem>> GetOrdersAsync(CancellationToken cancellationToken = default);
    Task<AdminOrderPage> GetPageAsync(string? query, string? status, int days, bool oldestFirst, int page,
        CancellationToken cancellationToken = default, string? customerUserId = null, int? variantId = null,
        bool fromAnalytics = false);
    Task<AdminOrderVariantFilter?> GetVariantAsync(int variantId, CancellationToken cancellationToken = default);
    Task<AdminOrderDetail?> GetOrderAsync(int orderId, CancellationToken cancellationToken = default);
}

public sealed class AdminOrderQueryService(ApplicationDbContext db, TimeProvider clock, ProductImageStore images) : IAdminOrderQueryService
{
    private const int PageSize = 10;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public Task<IReadOnlyList<AdminOrderListItem>> GetOrdersAsync(CancellationToken cancellationToken = default) =>
        ReadListAsync(db.Orders.AsNoTracking().OrderByDescending(order => order.OrderDate)
            .ThenByDescending(order => order.OrderId).Take(500), cancellationToken);

    public async Task<AdminOrderPage> GetPageAsync(string? query, string? status, int days, bool oldestFirst, int page,
        CancellationToken cancellationToken = default, string? customerUserId = null, int? variantId = null,
        bool fromAnalytics = false)
    {
        status = status == "open" || OrderStatuses.All.Contains(status ?? "") ? status : null;
        var orders = db.Orders.AsNoTracking();
        if (status == "open" || (fromAnalytics && (status != null || variantId.HasValue)))
            orders = orders.Where(order => order.PaymentMethod == OrderPaymentMethods.Cod);

        if (variantId.HasValue)
            orders = orders.Where(order => order.Items.Any(item => item.VariantId == variantId.Value));
        if (!string.IsNullOrEmpty(customerUserId))
            orders = orders.Where(order => order.CustomerUserId == customerUserId
                && order.PaymentMethod == OrderPaymentMethods.Cod);
        var keyword = (query ?? string.Empty).Trim();
        if (keyword.Length > 0)
        {
            keyword = keyword[..Math.Min(keyword.Length, 120)];
            orders = orders.Where(order =>
                EF.Functions.Collate(order.OrderCode, "Latin1_General_100_CI_AI").Contains(keyword) ||
                EF.Functions.Collate(order.RecipientName, "Latin1_General_100_CI_AI").Contains(keyword) ||
                order.Phone.Contains(keyword));
        }

        if (days is 1 or 7 or 30)
        {
            var today = clock.GetUtcNow().ToOffset(VietnamOffset).Date;
            var startUtc = new DateTimeOffset(today.AddDays(1 - days), VietnamOffset).UtcDateTime;
            var endUtc = new DateTimeOffset(today.AddDays(1), VietnamOffset).UtcDateTime;
            orders = orders.Where(order => order.OrderDate >= startUtc && order.OrderDate < endUtc);
        }

        var counts = await orders.GroupBy(order => order.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Status, group => group.Count, cancellationToken);
        var totalCount = status switch
        {
            null => counts.Values.Sum(),
            "open" => OrderStatuses.Open.Sum(state => counts.GetValueOrDefault(state)),
            _ => counts.GetValueOrDefault(status)
        };

        orders = status switch
        {
            "open" => orders.Where(order => OrderStatuses.Open.Contains(order.Status)),
            null => orders,
            _ => orders.Where(order => order.Status == status)
        };

        var variant = variantId is int id ? await GetVariantAsync(id, cancellationToken) : null;
        var summary = variantId.HasValue || status == "open"
            ? await GetSummaryAsync(orders, variantId, cancellationToken)
            : null;
        var pageCount = Math.Max(1, (int)Math.Ceiling((double)totalCount / PageSize));
        page = Math.Clamp(page, 1, pageCount);
        if (totalCount == 0)
            return new AdminOrderPage(page, PageSize, pageCount, totalCount, counts, [], summary, variant);

        var sorted = oldestFirst
            ? orders.OrderBy(order => order.OrderDate).ThenBy(order => order.OrderId)
            : orders.OrderByDescending(order => order.OrderDate).ThenByDescending(order => order.OrderId);
        var results = await ReadListAsync(sorted.Skip((page - 1) * PageSize).Take(PageSize), cancellationToken, variantId);
        return new AdminOrderPage(page, PageSize, pageCount, totalCount, counts, results, summary, variant);
    }

    private async Task<AdminOrderQuantitySummary> GetSummaryAsync(
        IQueryable<Order> orders, int? variantId, CancellationToken cancellationToken)
    {
        var quantities = await (from item in db.OrderItems.AsNoTracking()
                                join order in orders on item.OrderId equals order.OrderId
                                group item by order.Status into statusItems
                                select new
                                {
                                    Status = statusItems.Key,
                                    Total = statusItems.Sum(item => (long)item.Quantity),
                                    Variant = statusItems.Sum(item => item.VariantId == variantId ? (long)item.Quantity : 0L)
                                }).ToListAsync(cancellationToken);
        return new AdminOrderQuantitySummary(quantities.Sum(row => row.Total),
            variantId.HasValue ? quantities.Sum(row => row.Variant) : null,
            variantId.HasValue ? quantities.ToDictionary(row => row.Status, row => row.Variant) : new Dictionary<string, long>());
    }

    public async Task<AdminOrderVariantFilter?> GetVariantAsync(int variantId, CancellationToken cancellationToken = default)
    {
        var variant = await db.ProductVariants.AsNoTracking()
            .Where(row => row.VariantId == variantId)
            .Select(row => new
            {
                row.VariantId,
                ProductName = row.Product.Name,
                row.Product.SKU,
                row.Name,
                row.ImagePath,
                row.UpdatedAt,
                ProductImage = row.Product.ImagePath,
                row.Stock
            }).SingleOrDefaultAsync(cancellationToken);
        if (variant == null) return null;

        var image = images.ResolveVariant(variant.SKU, variant.Name, variant.ImagePath, variant.UpdatedAt)
            ?? images.Resolve(variant.ProductImage);
        return new AdminOrderVariantFilter(variant.VariantId, variant.ProductName, variant.Name, image, variant.Stock);
    }

    private static async Task<IReadOnlyList<AdminOrderListItem>> ReadListAsync(IQueryable<Order> query,
        CancellationToken cancellationToken, int? variantId = null)
    {
        var orders = await query
            .Select(x => new
            {
                x.OrderId,
                x.OrderCode,
                x.RecipientName,
                x.OrderDate,
                ItemCount = x.Items.Sum(item => (int?)item.Quantity) ?? 0,
                VariantQuantity = variantId.HasValue
                    ? x.Items.Where(item => item.VariantId == variantId).Sum(item => (long?)item.Quantity) ?? 0L
                    : (long?)null,
                x.Subtotal,
                x.ShippingFee,
                x.TotalAmount,
                x.PaymentMethod,
                x.Status,
                PaymentState = x.ZaloPayPayment == null ? null : x.ZaloPayPayment.State
            })
            .ToListAsync(cancellationToken);

        return orders.Select(x => new AdminOrderListItem(
            x.OrderId,
            x.OrderCode,
            x.RecipientName,
            x.OrderDate,
            x.ItemCount,
            x.Subtotal,
            x.ShippingFee,
            x.TotalAmount,
            x.PaymentMethod,
            x.Status,
            OrderStatuses.AllowedTransitions(x.Status, x.PaymentMethod),
            x.PaymentState,
            x.VariantQuantity)).ToArray();
    }

    public async Task<AdminOrderDetail?> GetOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await db.Orders.AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.StatusHistories)
            .Include(x => x.ZaloPayPayment)
            .SingleOrDefaultAsync(x => x.OrderId == orderId, cancellationToken);
        if (order is null)
            return null;

        return new AdminOrderDetail(
            order.OrderId,
            order.OrderCode,
            order.RecipientName,
            order.Phone,
            order.ShippingAddress,
            order.OrderDate,
            order.PaymentMethod,
            order.Status,
            order.Subtotal,
            order.ShippingFee,
            order.TotalAmount,
            order.Note,
            OrderStatuses.AllowedTransitions(order),
            order.Items.OrderBy(x => x.OrderItemId).Select(x => new AdminOrderItemDetail(
                x.ProductNameSnapshot,
                x.ProductSKUSnapshot,
                x.VariantNameSnapshot,
                x.UnitPrice,
                x.Quantity,
                x.LineTotal,
                x.OriginalUnitPrice,
                x.PromotionNameSnapshot)).ToArray(),
            order.StatusHistories.OrderBy(x => x.ChangedAt).ThenBy(x => x.HistoryId).Select(x => new AdminOrderHistoryDetail(
                x.OldStatus,
                x.NewStatus,
                x.ChangedAt,
                order.PaymentMethod == OrderPaymentMethods.ZaloPay &&
                    x.OldStatus == null && x.NewStatus == OrderStatuses.Pending &&
                    x.Note == "Đơn thử ZaloPay Sandbox, không giữ tồn kho và không giao hàng."
                    ? OrderService.ZaloPayOrderCreatedNote : x.Note)).ToArray(),
            order.ShippingMethodName,
            order.RecipientEmail,
            order.ZaloPayPayment?.State,
            order.VoucherCode,
            order.DiscountAmount);
    }
}
