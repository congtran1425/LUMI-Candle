using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.EntityFrameworkCore;

var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
    ?? throw new InvalidOperationException("Set ConnectionStrings__DefaultConnection to the isolated E2E database.");
var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connectionString).Options;
var images = new ProductImageStore(Path.Combine(Path.GetTempPath(), $"lumi-e2e-{Guid.NewGuid():N}"));
CatalogService Catalog(ApplicationDbContext db) => new(db,
    new ProductImageLibrary(db, images, Microsoft.Extensions.Logging.Abstractions.NullLogger<ProductImageLibrary>.Instance));
var outcomes = new List<(string Name, bool Passed, string Detail)>();
Order? multiItemOrder = null;
CheckoutOrderRequest? multiItemRequest = null;
Dictionary<int, int>? multiItemInitialStock = null;

async Task Run(string name, Func<Task> scenario)
{
    try
    {
        await scenario();
        outcomes.Add((name, true, "PASS"));
        Console.WriteLine($"PASS | {name}");
    }
    catch (Exception exception)
    {
        outcomes.Add((name, false, $"{exception.GetType().Name}: {exception.Message}"));
        Console.WriteLine($"FAIL | {name} | {exception.GetType().Name}: {exception.Message}");
    }
}

void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

await Run("multi-item COD checkout, snapshots, initial history, stock deduction and NULL fee/total", async () =>
{
    await using var db = new ApplicationDbContext(options);
    var lines = new[]
    {
        new CheckoutOrderLine(1, 2),
        new CheckoutOrderLine(3, 1),
        new CheckoutOrderLine(6, 2)
    };
    var variants = await db.ProductVariants.AsNoTracking().Include(x => x.Product)
        .Where(x => lines.Select(line => line.VariantId).Contains(x.VariantId))
        .ToDictionaryAsync(x => x.VariantId);
    Check(variants.Count == lines.Length, "Expected all selected seeded variants to exist.");
    multiItemInitialStock = variants.ToDictionary(x => x.Key, x => x.Value.Stock);
    var expectedSubtotal = lines.Sum(line => variants[line.VariantId].Price * line.Quantity);
    multiItemRequest = new CheckoutOrderRequest(
        Guid.NewGuid(),
        "Database V1 E2E Buyer",
        "0900000000",
        "LocalDB isolated test address",
        lines);

    multiItemOrder = await new OrderService(db).CreateCodOrderAsync(multiItemRequest);
    Check(multiItemOrder.Status == OrderStatuses.Pending, "New order must be pending.");
    Check(multiItemOrder.Subtotal == expectedSubtotal, "Subtotal must equal the sum of item line totals.");
    Check(multiItemOrder.ShippingFee is null && multiItemOrder.TotalAmount is null, "Fee and total must remain NULL before admin confirmation.");

    var persisted = await db.Orders.AsNoTracking().Include(x => x.Items).Include(x => x.StatusHistories)
        .SingleAsync(x => x.OrderId == multiItemOrder.OrderId);
    Check(persisted.Items.Count == lines.Length, "Expected all multi-item lines to persist.");
    Check(persisted.StatusHistories.Count == 1 && persisted.StatusHistories.Single().OldStatus is null &&
          persisted.StatusHistories.Single().NewStatus == OrderStatuses.Pending, "Initial pending history must be present.");
    foreach (var line in lines)
    {
        var variant = variants[line.VariantId];
        var item = persisted.Items.Single(x => x.VariantId == line.VariantId);
        Check(item.ProductNameSnapshot == variant.Product.Name, "Product name snapshot mismatch.");
        Check(item.ProductSKUSnapshot == variant.Product.SKU, "SKU snapshot mismatch.");
        Check(item.VariantNameSnapshot == variant.Name, "Variant name snapshot mismatch.");
        Check(item.UnitPrice == variant.Price && item.Quantity == line.Quantity && item.LineTotal == variant.Price * line.Quantity,
            "Price, quantity, or line total snapshot mismatch.");
        var currentStock = await db.ProductVariants.Where(x => x.VariantId == line.VariantId).Select(x => x.Stock).SingleAsync();
        Check(currentStock == multiItemInitialStock[line.VariantId] - line.Quantity, "Stock deduction mismatch.");
    }
});

await Run("duplicate CheckoutRequestId is idempotent; different content is rejected", async () =>
{
    Check(multiItemRequest is not null && multiItemOrder is not null && multiItemInitialStock is not null, "Multi-item checkout prerequisite failed.");
    var request = multiItemRequest!;
    var originalOrder = multiItemOrder!;
    var initialStock = multiItemInitialStock!;
    await using var db = new ApplicationDbContext(options);
    var service = new OrderService(db);
    var stockBefore = await db.ProductVariants.AsNoTracking().Where(x => initialStock.Keys.Contains(x.VariantId))
        .ToDictionaryAsync(x => x.VariantId, x => x.Stock);
    var replay = await service.CreateCodOrderAsync(request);
    Check(replay.OrderId == originalOrder.OrderId, "Replay must return the original order.");
    var stockAfterReplay = await db.ProductVariants.AsNoTracking().Where(x => initialStock.Keys.Contains(x.VariantId))
        .ToDictionaryAsync(x => x.VariantId, x => x.Stock);
    Check(stockBefore.OrderBy(x => x.Key).SequenceEqual(stockAfterReplay.OrderBy(x => x.Key)), "Replay deducted stock twice.");

    var altered = request with { RecipientName = "Different E2E Buyer" };
    var rejected = false;
    try { await service.CreateCodOrderAsync(altered); }
    catch (OrderRequestConflictException) { rejected = true; }
    Check(rejected, "Reusing the key with different content must be rejected.");
    var stockAfterConflict = await db.ProductVariants.AsNoTracking().Where(x => initialStock.Keys.Contains(x.VariantId))
        .ToDictionaryAsync(x => x.VariantId, x => x.Stock);
    Check(stockBefore.OrderBy(x => x.Key).SequenceEqual(stockAfterConflict.OrderBy(x => x.Key)), "Conflicting replay changed stock.");
});

await Run("simultaneous identical checkout requests share the last unit and return the same order", async () =>
{
    await using var db = new ApplicationDbContext(options);
    var product = await Catalog(db).CreateProductAsync(new NewProduct(
        1, 1, $"E2E-REPLAY-{Guid.NewGuid():N}", "E2E checkout replay", null, null, null, null, "/images/products/defaults/CANDLE-LAV-001.png",
        [new NewVariant("Last available unit", 15000, 1)]));
    var variantId = product.Variants.Single().VariantId;
    var request = new CheckoutOrderRequest(Guid.NewGuid(), "Replay E2E Buyer", "0900000003",
        "LocalDB replay test address", [new CheckoutOrderLine(variantId, 1, 15000)]);

    async Task<Order> Attempt()
    {
        await using var concurrentDb = new ApplicationDbContext(options);
        return await new OrderService(concurrentDb).CreateCodOrderAsync(request);
    }

    // Hold the same resource so both submissions reach checkout while the key is busy.
    await using var gate = await db.Database.BeginTransactionAsync();
    var resource = $"LUMI:Checkout:{request.CheckoutRequestId:N}";
    await db.Database.ExecuteSqlInterpolatedAsync($"""
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @LockTimeout = 5000;
        IF @result < 0 THROW 51000, 'Unable to hold the test checkout lock.', 1;
        """);

    var first = Attempt();
    var second = Attempt();
    var attempts = Task.WhenAll(first, second);
    await Task.WhenAny(attempts, Task.Delay(250));
    var waitedForLock = !first.IsCompleted && !second.IsCompleted;
    await gate.CommitAsync();
    var orders = await attempts.WaitAsync(TimeSpan.FromSeconds(15));

    Check(waitedForLock, "Both requests must wait while their checkout key is locked.");
    Check(orders[0].OrderId == orders[1].OrderId, "Concurrent retries must return the same order.");
    Check(await db.Orders.CountAsync(x => x.CheckoutRequestId == request.CheckoutRequestId) == 1,
        "The concurrent retry must persist exactly one order.");
    Check(await db.ProductVariants.Where(x => x.VariantId == variantId).Select(x => x.Stock).SingleAsync() == 0,
        "The last unit must be deducted exactly once.");
});

await Run("insufficient stock rolls back earlier line deductions and writes", async () =>
{
    await using var db = new ApplicationDbContext(options);
    var variantIds = new[] { 2, 3 };
    var stockBefore = await db.ProductVariants.AsNoTracking().Where(x => variantIds.Contains(x.VariantId))
        .ToDictionaryAsync(x => x.VariantId, x => x.Stock);
    var orderCountBefore = await db.Orders.CountAsync();
    var requestId = Guid.NewGuid();
    var rejected = false;
    try
    {
        await new OrderService(db).CreateCodOrderAsync(new CheckoutOrderRequest(
            requestId, "Rollback E2E Buyer", "0900000001", "LocalDB rollback test address",
            [new CheckoutOrderLine(2, 1), new CheckoutOrderLine(3, int.MaxValue)]));
    }
    catch (InsufficientStockException) { rejected = true; }
    Check(rejected, "Expected insufficient stock to reject checkout.");
    var stockAfter = await db.ProductVariants.AsNoTracking().Where(x => variantIds.Contains(x.VariantId))
        .ToDictionaryAsync(x => x.VariantId, x => x.Stock);
    Check(stockBefore.OrderBy(x => x.Key).SequenceEqual(stockAfter.OrderBy(x => x.Key)), "Earlier stock deduction was not rolled back.");
    Check(await db.Orders.CountAsync() == orderCountBefore, "Rejected checkout unexpectedly created an order.");
    Check(!await db.Orders.AnyAsync(x => x.CheckoutRequestId == requestId), "Rejected request key unexpectedly persisted.");
});

await Run("concurrent checkouts cannot oversell final stock; positive COD fee is locked", async () =>
{
    await using (var db = new ApplicationDbContext(options))
    {
        var sku = $"E2E-CONC-{Guid.NewGuid():N}"[..22].ToUpperInvariant();
        var product = await Catalog(db).CreateProductAsync(new NewProduct(
            1, 1, sku, "E2E concurrency candle", "Isolated concurrency test product", null, null, null, "/images/products/defaults/CANDLE-LAV-001.png",
            [new NewVariant("E2E variant", 50000, 5)]));
        var variantId = await db.ProductVariants.Where(x => x.ProductId == product.ProductId).Select(x => x.VariantId).SingleAsync();
        var requestIds = new[] { Guid.NewGuid(), Guid.NewGuid() };

        async Task<string> Attempt(Guid requestId)
        {
            await using var concurrentDb = new ApplicationDbContext(options);
            try
            {
                await new OrderService(concurrentDb).CreateCodOrderAsync(new CheckoutOrderRequest(
                    requestId, "Concurrent E2E Buyer", "0900000002", "LocalDB concurrency test address",
                    [new CheckoutOrderLine(variantId, 4)]));
                return "created";
            }
            catch (InsufficientStockException) { return "insufficient"; }
        }

        var results = await Task.WhenAll(requestIds.Select(Attempt));
        Check(results.Count(x => x == "created") == 1 && results.Count(x => x == "insufficient") == 1,
            $"Expected one success and one insufficient-stock result; got {string.Join(',', results)}.");
        var finalStock = await db.ProductVariants.Where(x => x.VariantId == variantId).Select(x => x.Stock).SingleAsync();
        Check(finalStock == 1, $"Expected one unit left after a single quantity-four checkout, got {finalStock}.");
        var committedOrder = await db.Orders.Include(x => x.Items)
            .SingleAsync(x => requestIds.Contains(x.CheckoutRequestId));
        Check(committedOrder.Items.Single().Quantity == 4, "Concurrent winner order item is incorrect.");

        var service = new OrderService(db);
        await service.ConfirmAsync(committedOrder.OrderId, 15000);
        var confirmed = await db.Orders.AsNoTracking().SingleAsync(x => x.OrderId == committedOrder.OrderId);
        Check(confirmed.Status == OrderStatuses.Processing && confirmed.ShippingFee == 15000 &&
              confirmed.TotalAmount == confirmed.Subtotal + 15000, "Positive shipping fee/COD total was not calculated correctly.");
        var rejectedFeeChange = false;
        try { await service.ConfirmAsync(committedOrder.OrderId, 20000); }
        catch (InvalidOrderTransitionException) { rejectedFeeChange = true; }
        var afterSecondConfirm = await db.Orders.AsNoTracking().SingleAsync(x => x.OrderId == committedOrder.OrderId);
        Check(rejectedFeeChange && afterSecondConfirm.ShippingFee == 15000 && afterSecondConfirm.TotalAmount == confirmed.TotalAmount,
            "Confirmed fee/total changed on a repeated confirmation.");
    }
});

await Run("admin zero-fee confirmation and cancellation restore inventory exactly once", async () =>
{
    Check(multiItemOrder is not null && multiItemInitialStock is not null, "Multi-item checkout prerequisite failed.");
    var originalOrder = multiItemOrder!;
    var initialStock = multiItemInitialStock!;
    await using var db = new ApplicationDbContext(options);
    var service = new OrderService(db);
    await service.ConfirmAsync(originalOrder.OrderId, 0, "Free shipping E2E confirmation");
    var confirmed = await db.Orders.AsNoTracking().SingleAsync(x => x.OrderId == originalOrder.OrderId);
    Check(confirmed.Status == OrderStatuses.Processing && confirmed.ShippingFee == 0 && confirmed.TotalAmount == confirmed.Subtotal,
        "Zero shipping fee must be stored and total must equal subtotal.");

    await service.TransitionAsync(originalOrder.OrderId, OrderStatuses.Cancelled, "E2E cancellation");
    var cancelled = await db.Orders.AsNoTracking().SingleAsync(x => x.OrderId == originalOrder.OrderId);
    Check(cancelled.Status == OrderStatuses.Cancelled && cancelled.ShippingFee == 0 && cancelled.TotalAmount == cancelled.Subtotal,
        "Cancellation after confirmation must retain locked COD values.");
    var histories = await db.OrderStatusHistories.AsNoTracking().Where(x => x.OrderId == originalOrder.OrderId)
        .OrderBy(x => x.HistoryId).ToListAsync();
    Check(histories.Select(x => x.NewStatus).SequenceEqual([OrderStatuses.Pending, OrderStatuses.Processing, OrderStatuses.Cancelled]),
        "Expected pending → processing → cancelled history.");

    var rejectedSecondCancel = false;
    try { await service.TransitionAsync(originalOrder.OrderId, OrderStatuses.Cancelled, "Duplicate E2E cancellation"); }
    catch (InvalidOrderTransitionException) { rejectedSecondCancel = true; }
    Check(rejectedSecondCancel, "Second cancellation must be rejected.");
    foreach (var pair in initialStock)
    {
        var stock = await db.ProductVariants.Where(x => x.VariantId == pair.Key).Select(x => x.Stock).SingleAsync();
        Check(stock == pair.Value, $"Variant {pair.Key} was not restored exactly once.");
    }
    Check(await db.OrderStatusHistories.CountAsync(x => x.OrderId == originalOrder.OrderId) == 3,
        "Rejected second cancellation must not add history.");
});

await Run("pending-order cancellation keeps fee/total NULL and restores inventory exactly once", async () =>
{
    await using var db = new ApplicationDbContext(options);
    const int variantId = 7;
    var stockBefore = await db.ProductVariants.Where(x => x.VariantId == variantId).Select(x => x.Stock).SingleAsync();
    var order = await new OrderService(db).CreateCodOrderAsync(new CheckoutOrderRequest(
        Guid.NewGuid(), "Pending Cancel E2E Buyer", "0900000003", "LocalDB pending cancellation address",
        [new CheckoutOrderLine(variantId, 1)]));
    var service = new OrderService(db);
    await service.TransitionAsync(order.OrderId, OrderStatuses.Cancelled, "Cancel before admin confirmation");
    var cancelled = await db.Orders.AsNoTracking().SingleAsync(x => x.OrderId == order.OrderId);
    Check(cancelled.Status == OrderStatuses.Cancelled && cancelled.ShippingFee is null && cancelled.TotalAmount is null,
        "Pre-confirmation cancellation must leave fee and total NULL.");
    Check(await db.ProductVariants.Where(x => x.VariantId == variantId).Select(x => x.Stock).SingleAsync() == stockBefore,
        "Pending cancellation did not restore stock.");
    var rejected = false;
    try { await service.TransitionAsync(order.OrderId, OrderStatuses.Cancelled); }
    catch (InvalidOrderTransitionException) { rejected = true; }
    Check(rejected, "Repeated pending cancellation must be rejected.");
    Check(await db.ProductVariants.Where(x => x.VariantId == variantId).Select(x => x.Stock).SingleAsync() == stockBefore,
        "Repeated pending cancellation restored stock twice.");
    Check(await db.OrderStatusHistories.CountAsync(x => x.OrderId == order.OrderId) == 2,
        "Repeated pending cancellation must not add status history.");
});

var failed = outcomes.Count(x => !x.Passed);
Console.WriteLine($"SUMMARY | {outcomes.Count - failed} passed | {failed} failed | database remains isolated for inspection");
if (failed > 0)
    Environment.ExitCode = 1;
