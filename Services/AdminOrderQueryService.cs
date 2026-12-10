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
    IReadOnlyList<string> AllowedTransitions);

public sealed record AdminOrderItemDetail(
    string ProductName,
    string ProductSKU,
    string VariantName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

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
    IReadOnlyList<AdminOrderHistoryDetail> StatusHistory);

public interface IAdminOrderQueryService
{
    Task<IReadOnlyList<AdminOrderListItem>> GetOrdersAsync(CancellationToken cancellationToken = default);
    Task<AdminOrderDetail?> GetOrderAsync(int orderId, CancellationToken cancellationToken = default);
}

public sealed class AdminOrderQueryService(ApplicationDbContext db) : IAdminOrderQueryService
{
    public async Task<IReadOnlyList<AdminOrderListItem>> GetOrdersAsync(CancellationToken cancellationToken = default)
    {
        var orders = await db.Orders.AsNoTracking()
            .OrderByDescending(x => x.OrderDate)
            .ThenByDescending(x => x.OrderId)
            .Take(500)
            .Select(x => new
            {
                x.OrderId,
                x.OrderCode,
                x.RecipientName,
                x.OrderDate,
                ItemCount = x.Items.Sum(item => (int?)item.Quantity) ?? 0,
                x.Subtotal,
                x.ShippingFee,
                x.TotalAmount,
                x.PaymentMethod,
                x.Status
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
            OrderStatuses.AllowedTransitions(x.Status))).ToArray();
    }

    public async Task<AdminOrderDetail?> GetOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await db.Orders.AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.StatusHistories)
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
            OrderStatuses.AllowedTransitions(order.Status),
            order.Items.OrderBy(x => x.OrderItemId).Select(x => new AdminOrderItemDetail(
                x.ProductNameSnapshot,
                x.ProductSKUSnapshot,
                x.VariantNameSnapshot,
                x.UnitPrice,
                x.Quantity,
                x.LineTotal)).ToArray(),
            order.StatusHistories.OrderBy(x => x.ChangedAt).ThenBy(x => x.HistoryId).Select(x => new AdminOrderHistoryDetail(
                x.OldStatus,
                x.NewStatus,
                x.ChangedAt,
                x.Note)).ToArray());
    }
}
