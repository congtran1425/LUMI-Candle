using System.Data;
using System.Globalization;
using LUMI_Candle.Services.Checkout;
using LUMI_Candle.Services.Vouchers;
using LUMI_Candle.Services.Promotions;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LUMI_Candle.Services;

public sealed record CheckoutOrderLine(int VariantId, int Quantity, decimal? ExpectedUnitPrice = null);

public sealed record CheckoutOrderRequest(
    Guid CheckoutRequestId,
    string RecipientName,
    string Phone,
    string ShippingAddress,
    IReadOnlyCollection<CheckoutOrderLine> Items,
    string? Note = null,
    bool ReplayOnly = false,
    string? CustomerUserId = null,
    CheckoutDelivery? Delivery = null,
    decimal? ExpectedMerchandiseSubtotal = null,
    string? VoucherCode = null,
    decimal? ExpectedVoucherDiscount = null);

public interface IOrderService
{
    Task<Order> CreateCodOrderAsync(CheckoutOrderRequest request, CancellationToken cancellationToken = default);
    Task<Order> CreateOrderAsync(CheckoutOrderRequest request, CancellationToken cancellationToken = default);
    Task ExpireZaloPayAsync(int orderId, CancellationToken cancellationToken = default);
    Task CancelCustomerOrderAsync(string userId, string orderCode, CancellationToken cancellationToken = default);
    Task ConfirmAsync(int orderId, decimal shippingFee, string? note = null, CancellationToken cancellationToken = default);
    Task TransitionAsync(int orderId, string newStatus, string? note = null, CancellationToken cancellationToken = default);
}

public sealed class OrderRequestConflictException(string message) : InvalidOperationException(message);
public sealed class InsufficientStockException(int variantId) : InvalidOperationException($"Variant {variantId} is inactive or has insufficient stock.");
public sealed class InvalidOrderTransitionException(string message) : InvalidOperationException(message);
public sealed class CheckoutBusyException : InvalidOperationException;
public sealed class CheckoutPriceChangedException : InvalidOperationException;
public sealed class CheckoutReplayNotFoundException : InvalidOperationException;
public sealed class CustomerCheckoutLockedException : InvalidOperationException;

public sealed class OrderService(ApplicationDbContext db, IPricingService? pricingService = null, VoucherService? vouchers = null) : IOrderService
{
    internal const string ZaloPayOrderCreatedNote = "Đơn ZaloPay được tạo, không giữ tồn kho và không giao hàng.";
    internal const string CustomerCancelledNote = "Khách hủy đơn.";

    private VoucherService Vouchers => vouchers ?? new VoucherService(db, TimeProvider.System);
    private readonly IPricingService pricing = pricingService ?? new PricingService(db);

    public Task<Order> CreateCodOrderAsync(CheckoutOrderRequest request, CancellationToken cancellationToken = default) =>
        CreateOrderAsync(request, cancellationToken);

    public async Task<Order> CreateOrderAsync(CheckoutOrderRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);
        var quantities = request.Items.GroupBy(x => x.VariantId).ToDictionary(x => x.Key, x => x.Sum(line => line.Quantity));
        var expectedPrices = request.Items.Where(x => x.ExpectedUnitPrice.HasValue)
            .ToLookup(x => x.VariantId, x => x.ExpectedUnitPrice!.Value);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await AcquireCheckoutLockAsync(transaction, request.CheckoutRequestId, cancellationToken);
        await EnsureCustomerCanOrderAsync(request.CustomerUserId, cancellationToken);
        var existing = await db.Orders.AsNoTracking().Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.CheckoutRequestId == request.CheckoutRequestId, cancellationToken);
        if (existing is not null)
        {
            EnsureSameRequest(existing, request, quantities, expectedPrices);
            await transaction.RollbackAsync(cancellationToken);
            return existing;
        }
        if (request.ReplayOnly)
            throw new CheckoutReplayNotFoundException();

        await PricingService.LockAsync(db, cancellationToken);

        var variants = await db.ProductVariants.AsNoTracking()
            .Where(x => quantities.Keys.Contains(x.VariantId) && x.IsActive && x.Product.IsActive && x.Product.Category.IsActive)
            .Select(x => new
            {
                x.VariantId,
                ProductName = x.Product.Name,
                ProductSku = x.Product.SKU,
                VariantName = x.Name,
                x.Price,
                x.Stock
            })
            .ToDictionaryAsync(x => x.VariantId, cancellationToken);

        if (variants.Count != quantities.Count)
        {
            var missingId = quantities.Keys.First(id => !variants.ContainsKey(id));
            throw new InsufficientStockException(missingId);
        }

        var now = DateTime.UtcNow;
        var normalizedPhone = PhoneNumber.Normalize(request.Phone);
        var quote = await pricing.GetCheckoutQuoteAsync(
            quantities.Select(line => new PromotionQuoteRequestLine(line.Key, line.Value)),
            request.CustomerUserId, normalizedPhone, now, cancellationToken);
        var firstPrices = quote.Lines.GroupBy(line => line.VariantId)
            .ToDictionary(group => group.Key, group => group.Min(line => line.UnitPrice));
        if (expectedPrices.Any(group => group.Any(price => price != firstPrices[group.Key])) ||
            request.ExpectedMerchandiseSubtotal is { } subtotal && subtotal != quote.Subtotal)
            throw new CheckoutPriceChangedException();

        var order = new Order
        {
            OrderCode = $"LUMI-{request.CheckoutRequestId:N}".ToUpperInvariant(),
            CheckoutRequestId = request.CheckoutRequestId,
            CustomerUserId = request.CustomerUserId,
            RecipientName = request.RecipientName.Trim(),
            Phone = request.Phone.Trim(),
            PhoneNormalized = normalizedPhone,
            ShippingAddress = request.ShippingAddress.Trim(),
            OrderDate = now,
            PaymentMethod = request.Delivery?.PaymentMethod ?? OrderPaymentMethods.Cod,
            RecipientEmail = request.Delivery?.Email,
            ShippingMethodCode = request.Delivery?.Shipping.Code,
            ShippingMethodName = request.Delivery?.Shipping.Name,
            ShippingFee = request.Delivery?.Shipping.Fee,
            Status = OrderStatuses.Pending,
            Note = NormalizeNote(request.Note),
            Items = quote.Lines.Select(line =>
            {
                var variant = variants[line.VariantId];
                return new OrderItem
                {
                    VariantId = variant.VariantId,
                    ProductNameSnapshot = variant.ProductName,
                    ProductSKUSnapshot = variant.ProductSku,
                    VariantNameSnapshot = variant.VariantName,
                    UnitPrice = line.UnitPrice,
                    OriginalUnitPrice = line.OriginalPrice,
                    PromotionId = line.PromotionId,
                    PromotionNameSnapshot = line.PromotionName,
                    Quantity = line.Quantity,
                    LineTotal = line.UnitPrice * line.Quantity
                };
            }).ToList()
        };
        if (order.Items.Any(item => item.LineTotal > DatabaseMoney.Maximum))
            throw new ArgumentException("Thành tiền của một dòng vượt giới hạn lưu trữ.", nameof(request));

        order.Subtotal = order.Items.Sum(x => x.LineTotal);
        if (order.Subtotal > DatabaseMoney.Maximum)
            throw new ArgumentException("Tổng tiền vượt giới hạn lưu trữ.", nameof(request));

        if (request.Delivery is { } delivery && delivery.ExpectedFee != delivery.Shipping.Fee)
            throw new CheckoutPriceChangedException();

        if (VoucherService.NormalizeCode(request.VoucherCode) is { } code)
            await Vouchers.ReserveAsync(order, code, request.ExpectedVoucherDiscount, cancellationToken);

        order.TotalAmount = order.Subtotal + order.ShippingFee - order.DiscountAmount;
        if (order.TotalAmount > DatabaseMoney.Maximum)
            throw new ArgumentException("Tổng tiền vượt giới hạn lưu trữ.", nameof(request));

        var isSandbox = order.PaymentMethod == OrderPaymentMethods.ZaloPay;
        if (isSandbox)
        {
            if (order.TotalAmount is null or < 1_000m)
                throw new ArgumentException("ZaloPay yêu cầu đơn hàng có tổng tiền từ 1.000đ.", nameof(request));

            var vietnamDate = now.AddHours(7).ToString("yyMMdd", CultureInfo.InvariantCulture);
            order.ZaloPayPayment = new ZaloPayPayment
            {
                AppTransactionId = $"{vietnamDate}_{order.CheckoutRequestId:N}",
                ExpiresAt = now.AddMinutes(15),
                NextQueryAt = now.AddMinutes(1)
            };
        }

        order.StatusHistories.Add(new OrderStatusHistory
        {
            OldStatus = null,
            NewStatus = OrderStatuses.Pending,
            ChangedAt = now,
            Note = isSandbox
                ? ZaloPayOrderCreatedNote
                : "Đơn COD được tạo."
        });

        if (isSandbox)
        {
            foreach (var (variantId, quantity) in quantities)
            {
                if (variants[variantId].Stock < quantity)
                    throw new InsufficientStockException(variantId);
            }
        }
        else
        {
            foreach (var (variantId, quantity) in quantities.OrderBy(pair => pair.Key))
            {
                var price = variants[variantId].Price;
                var affected = await db.ProductVariants
                    .Where(x => x.VariantId == variantId && x.IsActive && x.Product.IsActive && x.Product.Category.IsActive &&
                                x.Stock >= quantity && x.Price == price)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.Stock, x => x.Stock - quantity), cancellationToken);
                if (affected != 1)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw new InsufficientStockException(variantId);
                }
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

            EnsureSameRequest(duplicate, request, quantities, expectedPrices);
            return duplicate;
        }
    }

    public async Task ConfirmAsync(int orderId, decimal shippingFee, string? note = null, CancellationToken cancellationToken = default)
    {
        if (!DatabaseMoney.IsWholeVnd(shippingFee))
        {
            throw new ArgumentOutOfRangeException(nameof(shippingFee), "Shipping fee must be a non-negative whole VND amount.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var pending = await db.Orders.AsNoTracking()
            .SingleOrDefaultAsync(x => x.OrderId == orderId, cancellationToken)
            ?? throw new KeyNotFoundException($"Order {orderId} was not found.");
        if (pending.Status != OrderStatuses.Pending)
        {
            throw new InvalidOrderTransitionException("Only a pending order can be confirmed.");
        }

        if (!OrderStatuses.AllowedTransitions(pending).Contains(OrderStatuses.Processing))
            throw new InvalidOrderTransitionException("Đơn ZaloPay này không thể chuyển sang giao hàng.");

        if (pending.ShippingMethodCode is not null && pending.ShippingFee != shippingFee)
            throw new InvalidOrderTransitionException("Phí giao hàng của đơn đã được chốt khi khách đặt hàng.");

        var total = pending.Subtotal + shippingFee - pending.DiscountAmount;
        if (total > DatabaseMoney.Maximum)
            throw new ArgumentOutOfRangeException(nameof(shippingFee), "Tổng COD vượt giới hạn lưu trữ.");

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
            Note = NormalizeNote(note) ?? $"Đã xác nhận đơn; phí giao hàng {shippingFee:0} VND."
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
        if (newStatus == OrderStatuses.Cancelled)
            await PricingService.LockAsync(db, cancellationToken);
        var order = await FindOrderWithItemsAsync(orderId, cancellationToken);
        var valid = OrderStatuses.AllowedTransitions(order).Contains(newStatus, StringComparer.Ordinal);
        if (!valid)
        {
            throw new InvalidOrderTransitionException($"Transition from '{order.Status}' to '{newStatus}' is not allowed.");
        }

        await ApplyTransitionAsync(order, newStatus, note, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task CancelCustomerOrderAsync(string userId, string orderCode, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PricingService.LockAsync(db, cancellationToken);
        var order = await db.Orders.AsNoTracking().Include(row => row.Items).SingleOrDefaultAsync(row =>
            row.OrderCode == orderCode && row.CustomerUserId == userId && row.PaymentMethod == OrderPaymentMethods.Cod,
            cancellationToken) ?? throw new KeyNotFoundException("Order was not found.");
        if (order.Status != OrderStatuses.Pending)
            throw new InvalidOrderTransitionException("Only a pending customer order can be cancelled.");

        await ApplyTransitionAsync(order, OrderStatuses.Cancelled, CustomerCancelledNote, cancellationToken, userId);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ExpireZaloPayAsync(int orderId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var affected = await db.ZaloPayPayments
            .Where(payment => payment.OrderId == orderId && payment.State == ZaloPayPaymentStates.Pending)
            .ExecuteUpdateAsync(update => update.SetProperty(payment => payment.State, ZaloPayPaymentStates.Expired), cancellationToken);
        if (affected == 0)
            return;

        var order = await FindOrderWithItemsAsync(orderId, cancellationToken);
        if (order.Status != OrderStatuses.Pending)
            throw new InvalidOrderTransitionException("Đơn ZaloPay đã chuyển trạng thái trước khi hết hạn.");

        await ApplyTransitionAsync(order, OrderStatuses.Cancelled, "Giao dịch ZaloPay hết hạn.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<Order> FindOrderWithItemsAsync(int orderId, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking()
            .Include(order => order.Items)
            .SingleOrDefaultAsync(order => order.OrderId == orderId, cancellationToken)
        ?? throw new KeyNotFoundException($"Order {orderId} was not found.");

    private async Task ApplyTransitionAsync(Order order, string newStatus, string? note, CancellationToken cancellationToken,
        string? requiredCustomerUserId = null)
    {
        var oldStatus = order.Status;
        var affected = await db.Orders.Where(x => x.OrderId == order.OrderId && x.Status == oldStatus &&
            (requiredCustomerUserId == null || x.CustomerUserId == requiredCustomerUserId))
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, newStatus), cancellationToken);
        if (affected != 1)
        {
            throw new InvalidOrderTransitionException("The order changed concurrently and the transition was not applied.");
        }

        if (newStatus == OrderStatuses.Cancelled)
            await Vouchers.ReleaseAsync(order, cancellationToken);

        if (newStatus == OrderStatuses.Cancelled && order.PaymentMethod == OrderPaymentMethods.Cod)
        {
            foreach (var item in order.Items.OrderBy(item => item.VariantId))
            {
                await db.ProductVariants.Where(x => x.VariantId == item.VariantId)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.Stock, x => x.Stock + item.Quantity), cancellationToken);
            }
        }

        db.OrderStatusHistories.Add(new OrderStatusHistory
        {
            OrderId = order.OrderId,
            OldStatus = oldStatus,
            NewStatus = newStatus,
            ChangedAt = DateTime.UtcNow,
            Note = NormalizeNote(note)
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureCustomerCanOrderAsync(string? customerId, CancellationToken cancellationToken)
    {
        if (customerId is null)
            return;

        // Hold the account read through commit so a concurrent suspension cannot overtake a checkout.
        var now = DateTimeOffset.UtcNow;
        var allowed = await db.Users
            .FromSql($"SELECT * FROM [AspNetUsers] WITH (HOLDLOCK) WHERE [Id] = {customerId}")
            .AnyAsync(user => user.LockedAt == null &&
                (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd <= now), cancellationToken);
        if (!allowed)
            throw new CustomerCheckoutLockedException();
    }

    private async Task AcquireCheckoutLockAsync(IDbContextTransaction transaction, Guid requestId, CancellationToken cancellationToken)
    {
        // Acquire the per-request lock before checking for a replay or touching inventory.
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 5000;
            SELECT @result;
            """;
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255)
        {
            Value = $"LUMI:Checkout:{requestId:N}"
        });

        var result = await command.ExecuteScalarAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (result is -1 or -2 or -3)
            throw new CheckoutBusyException();
        if (result is not int code || code < 0)
            throw new InvalidOperationException($"Unable to acquire the checkout lock (result: {result}).");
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
        if (request.Items is null || request.Items.Count == 0 ||
            request.Items.Any(x => x is null || x.VariantId <= 0 || x.Quantity <= 0))
            throw new ArgumentException("An order must contain at least one valid variant and positive quantity.", nameof(request));
        if (request.Items.Any(x => x.ExpectedUnitPrice is decimal price && !DatabaseMoney.IsWholeVnd(price)) ||
            request.ExpectedMerchandiseSubtotal is decimal subtotal && !DatabaseMoney.IsWholeVnd(subtotal))
            throw new ArgumentException("Đơn giá phải là số nguyên VND trong giới hạn lưu trữ.", nameof(request));
        if (request.ExpectedVoucherDiscount is decimal discount && !DatabaseMoney.IsWholeVnd(discount))
            throw new ArgumentException("Tiền giảm không hợp lệ.", nameof(request));
        if (request.Items.GroupBy(x => x.VariantId).Any(group => group.Sum(x => (long)x.Quantity) > int.MaxValue))
            throw new ArgumentException("Total quantity for a variant is too large.", nameof(request));
    }

    private static void EnsureSameRequest(Order existing, CheckoutOrderRequest request,
        IReadOnlyDictionary<int, int> quantities, ILookup<int, decimal> expectedPrices)
    {
        var groups = existing.Items.GroupBy(item => item.VariantId).ToArray();
        var sameItems = groups.Length == quantities.Count && groups.All(group =>
            quantities.TryGetValue(group.Key, out var quantity) && group.Sum(item => item.Quantity) == quantity &&
            expectedPrices[group.Key].All(price => price == group.Min(item => item.UnitPrice))) &&
            (request.ExpectedMerchandiseSubtotal is null || request.ExpectedMerchandiseSubtotal == existing.Subtotal);
        if (!sameItems || existing.CustomerUserId != request.CustomerUserId || existing.RecipientName != request.RecipientName.Trim() || existing.Phone != request.Phone.Trim() ||
            existing.ShippingAddress != request.ShippingAddress.Trim() || existing.Note != NormalizeNote(request.Note) ||
            existing.VoucherCode != VoucherService.NormalizeCode(request.VoucherCode) ||
            (request.ExpectedVoucherDiscount is decimal discount && existing.DiscountAmount != discount) ||
            existing.RecipientEmail != request.Delivery?.Email ||
            existing.ShippingMethodCode != request.Delivery?.Shipping.Code ||
            existing.PaymentMethod != (request.Delivery?.PaymentMethod ?? OrderPaymentMethods.Cod) ||
            (request.Delivery is { } delivery && existing.ShippingFee != delivery.ExpectedFee))
        {
            throw new OrderRequestConflictException("CheckoutRequestId was already used with different order content.");
        }
    }

    private static string? NormalizeNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
