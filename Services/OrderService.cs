using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed record CheckoutOrderLine(int VariantId, int Quantity);

public sealed record CheckoutOrderRequest(
    Guid CheckoutRequestId,
    string RecipientName,
    string Phone,
    string ShippingAddress,
    IReadOnlyCollection<CheckoutOrderLine> Items,
    string? Note = null);

public interface IOrderService
{
    Task<Order> CreateCodOrderAsync(CheckoutOrderRequest request, CancellationToken cancellationToken = default);
    Task ConfirmAsync(int orderId, decimal shippingFee, string? note = null, CancellationToken cancellationToken = default);
    Task TransitionAsync(int orderId, string newStatus, string? note = null, CancellationToken cancellationToken = default);
}

public sealed class OrderRequestConflictException(string message) : InvalidOperationException(message);
public sealed class InsufficientStockException(int variantId) : InvalidOperationException($"Variant {variantId} is inactive or has insufficient stock.");
public sealed class InvalidOrderTransitionException(string message) : InvalidOperationException(message);

public sealed class OrderService(ApplicationDbContext db) : IOrderService
{
    public async Task<Order> CreateCodOrderAsync(CheckoutOrderRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);
        var quantities = request.Items.GroupBy(x => x.VariantId).ToDictionary(x => x.Key, x => x.Sum(line => line.Quantity));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var existing = await db.Orders.AsNoTracking().Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.CheckoutRequestId == request.CheckoutRequestId, cancellationToken);
        if (existing is not null)
        {
            EnsureSameRequest(existing, request, quantities);
            await transaction.RollbackAsync(cancellationToken);
            return existing;
        }

        var variants = await db.ProductVariants.AsNoTracking()
            .Where(x => quantities.Keys.Contains(x.VariantId) && x.IsActive && x.Product.IsActive)
            .Select(x => new
            {
                x.VariantId,
                x.ProductId,
                ProductName = x.Product.Name,
                ProductSku = x.Product.SKU,
                VariantName = x.Name,
                x.Price
            })
            .ToDictionaryAsync(x => x.VariantId, cancellationToken);

        if (variants.Count != quantities.Count)
        {
            var missingId = quantities.Keys.First(id => !variants.ContainsKey(id));
            throw new InsufficientStockException(missingId);
        }

        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderCode = $"LUMI-{request.CheckoutRequestId:N}".ToUpperInvariant(),
            CheckoutRequestId = request.CheckoutRequestId,
            RecipientName = request.RecipientName.Trim(),
            Phone = request.Phone.Trim(),
            ShippingAddress = request.ShippingAddress.Trim(),
            OrderDate = now,
            PaymentMethod = "COD",
            Status = OrderStatuses.Pending,
            Note = NormalizeNote(request.Note),
            Items = quantities.Select(pair =>
            {
                var variant = variants[pair.Key];
                return new OrderItem
                {
                    VariantId = variant.VariantId,
                    ProductNameSnapshot = variant.ProductName,
                    ProductSKUSnapshot = variant.ProductSku,
                    VariantNameSnapshot = variant.VariantName,
                    UnitPrice = variant.Price,
                    Quantity = pair.Value,
                    LineTotal = variant.Price * pair.Value
                };
            }).ToList()
        };
        order.Subtotal = order.Items.Sum(x => x.LineTotal);
        order.StatusHistories.Add(new OrderStatusHistory
        {
            OldStatus = null,
            NewStatus = OrderStatuses.Pending,
            ChangedAt = now,
            Note = "Đơn COD được tạo."
        });

        foreach (var pair in quantities)
        {
            var variantId = pair.Key;
            var quantity = pair.Value;
            var affected = await db.ProductVariants
                .Where(x => x.VariantId == variantId && x.IsActive && x.Product.IsActive && x.Stock >= quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Stock, x => x.Stock - quantity), cancellationToken);
            if (affected != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                throw new InsufficientStockException(variantId);
            }
        }

        db.Orders.Add(order);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return order;
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            var duplicate = await db.Orders.AsNoTracking().Include(x => x.Items)
                .SingleOrDefaultAsync(x => x.CheckoutRequestId == request.CheckoutRequestId, cancellationToken);
            if (duplicate is null)
            {
                throw;
            }

            EnsureSameRequest(duplicate, request, quantities);
            return duplicate;
        }
    }

    public async Task ConfirmAsync(int orderId, decimal shippingFee, string? note = null, CancellationToken cancellationToken = default)
    {
        if (shippingFee < 0 || decimal.Truncate(shippingFee) != shippingFee)
        {
            throw new ArgumentOutOfRangeException(nameof(shippingFee), "Shipping fee must be a non-negative whole VND amount.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var pending = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, cancellationToken)
            ?? throw new KeyNotFoundException($"Order {orderId} was not found.");
        if (pending.Status != OrderStatuses.Pending)
        {
            throw new InvalidOrderTransitionException("Only a pending order can be confirmed.");
        }

        var total = pending.Subtotal + shippingFee;
        var now = DateTime.UtcNow;
        var affected = await db.Orders.Where(x => x.OrderId == orderId && x.Status == OrderStatuses.Pending)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Status, OrderStatuses.Processing)
                .SetProperty(x => x.ShippingFee, shippingFee)
                .SetProperty(x => x.TotalAmount, total), cancellationToken);
        if (affected != 1)
        {
            throw new InvalidOrderTransitionException("The order changed concurrently and could not be confirmed.");
        }

        db.OrderStatusHistories.Add(new OrderStatusHistory
        {
            OrderId = orderId,
            OldStatus = OrderStatuses.Pending,
            NewStatus = OrderStatuses.Processing,
            ChangedAt = now,
            Note = NormalizeNote(note) ?? $"Đã xác nhận COD; phí giao hàng {shippingFee:0} VND."
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task TransitionAsync(int orderId, string newStatus, string? note = null, CancellationToken cancellationToken = default)
    {
        if (newStatus is not (OrderStatuses.Shipping or OrderStatuses.Completed or OrderStatuses.Cancelled))
        {
            throw new ArgumentException("Use ConfirmAsync to confirm orders; target must be shipping, completed, or cancelled.", nameof(newStatus));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await db.Orders.AsNoTracking().Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.OrderId == orderId, cancellationToken)
            ?? throw new KeyNotFoundException($"Order {orderId} was not found.");

        var valid = OrderStatuses.AllowedTransitions(order.Status).Contains(newStatus, StringComparer.Ordinal);
        if (!valid)
        {
            throw new InvalidOrderTransitionException($"Transition from '{order.Status}' to '{newStatus}' is not allowed.");
        }

        var oldStatus = order.Status;
        var affected = await db.Orders.Where(x => x.OrderId == orderId && x.Status == oldStatus)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, newStatus), cancellationToken);
        if (affected != 1)
        {
            throw new InvalidOrderTransitionException("The order changed concurrently and the transition was not applied.");
        }

        if (newStatus == OrderStatuses.Cancelled)
        {
            foreach (var item in order.Items)
            {
                await db.ProductVariants.Where(x => x.VariantId == item.VariantId)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.Stock, x => x.Stock + item.Quantity), cancellationToken);
            }
        }

        db.OrderStatusHistories.Add(new OrderStatusHistory
        {
            OrderId = orderId,
            OldStatus = oldStatus,
            NewStatus = newStatus,
            ChangedAt = DateTime.UtcNow,
            Note = NormalizeNote(note)
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static void ValidateRequest(CheckoutOrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CheckoutRequestId == Guid.Empty)
            throw new ArgumentException("CheckoutRequestId must be a non-empty GUID.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.RecipientName) || request.RecipientName.Trim().Length > 150)
            throw new ArgumentException("Recipient name is required and must be at most 150 characters.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Phone) || request.Phone.Trim().Length > 20)
            throw new ArgumentException("Phone is required and must be at most 20 characters.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.ShippingAddress) || request.ShippingAddress.Trim().Length > 500)
            throw new ArgumentException("Shipping address is required and must be at most 500 characters.", nameof(request));
        if (request.Note?.Length > 500)
            throw new ArgumentException("Note must be at most 500 characters.", nameof(request));
        if (request.Items is null || request.Items.Count == 0 || request.Items.Any(x => x.VariantId <= 0 || x.Quantity <= 0))
            throw new ArgumentException("An order must contain at least one valid variant and positive quantity.", nameof(request));
        if (request.Items.GroupBy(x => x.VariantId).Any(group => group.Sum(x => (long)x.Quantity) > int.MaxValue))
            throw new ArgumentException("Total quantity for a variant is too large.", nameof(request));
    }

    private static void EnsureSameRequest(Order existing, CheckoutOrderRequest request, IReadOnlyDictionary<int, int> quantities)
    {
        var sameItems = existing.Items.Count == quantities.Count && existing.Items.All(item =>
            quantities.TryGetValue(item.VariantId, out var quantity) && item.Quantity == quantity);
        if (!sameItems || existing.RecipientName != request.RecipientName.Trim() || existing.Phone != request.Phone.Trim() ||
            existing.ShippingAddress != request.ShippingAddress.Trim() || existing.Note != NormalizeNote(request.Note))
        {
            throw new OrderRequestConflictException("CheckoutRequestId was already used with different order content.");
        }
    }

    private static string? NormalizeNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
