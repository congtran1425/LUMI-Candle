using System.Text.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Checkout;

public sealed class ZaloPayCheckout(
    ApplicationDbContext db, IOrderService orders, ZaloPayGateway gateway, TimeProvider clock,
    ILogger<ZaloPayCheckout> logger)
{
    private static readonly TimeSpan FinalQueryGrace = TimeSpan.FromMinutes(1);
    public bool IsEnabled => gateway.IsConfigured;

    public async Task StartAsync(int orderId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var changed = await db.ZaloPayPayments
            .Where(payment => payment.OrderId == orderId && payment.State == ZaloPayPaymentStates.Pending &&
                payment.StartedAt == null && payment.ExpiresAt > now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(payment => payment.StartedAt, now)
                .SetProperty(payment => payment.NextQueryAt, now.AddMinutes(1)), cancellationToken);
        if (changed == 0)
            return;

        var payment = await db.ZaloPayPayments.AsNoTracking().Include(payment => payment.Order)
            .SingleAsync(payment => payment.OrderId == orderId, cancellationToken);
        try
        {
            var result = await gateway.CreateAsync(payment, cancellationToken);
            if (result.ReturnCode != 1)
            {
                logger.LogWarning("ZaloPay could not initialize order {OrderId}. Result {Code}/{SubCode}.",
                    orderId, result.ReturnCode, result.SubReturnCode);
                return;
            }

            var qrCode = result.QrCode is { Length: > 0 and <= 1024 } ? result.QrCode : null;
            var url = ZaloPayGateway.ValidPaymentUrl(result.OrderUrl);
            await db.ZaloPayPayments.Where(payment => payment.OrderId == orderId)
                .ExecuteUpdateAsync(update => update.SetProperty(payment => payment.QrCode, qrCode)
                    .SetProperty(payment => payment.OrderUrl, url), cancellationToken);
        }
        catch (Exception exception) when (IsGatewayFailure(exception, cancellationToken))
        {
            logger.LogWarning("ZaloPay initialization needs reconciliation for order {OrderId}.", orderId);
        }
    }

    public Task<ZaloPayPayment?> FindAsync(Guid checkoutRequestId, CancellationToken cancellationToken) =>
        db.ZaloPayPayments.AsNoTracking().Include(payment => payment.Order)
            .SingleOrDefaultAsync(payment => payment.Order.CheckoutRequestId == checkoutRequestId, cancellationToken);

    public async Task<bool> ConfirmAsync(string appTransactionId, long amount, long transactionId, CancellationToken cancellationToken)
    {
        if (amount <= 0 || transactionId <= 0)
            return false;

        var payment = await db.ZaloPayPayments.AsNoTracking()
            .Where(payment => payment.AppTransactionId == appTransactionId && payment.Order.TotalAmount == amount)
            .Select(payment => new { payment.OrderId })
            .SingleOrDefaultAsync(cancellationToken);
        if (payment is null)
            return false;

        var attempt = db.ZaloPayPayments.Where(row => row.OrderId == payment.OrderId);
        var now = clock.GetUtcNow().UtcDateTime;
        var updated = await attempt.Where(row => row.State == ZaloPayPaymentStates.Pending)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.State, ZaloPayPaymentStates.Paid)
                .SetProperty(row => row.ProviderTransactionId, transactionId)
                .SetProperty(row => row.PaidAt, now), cancellationToken);
        if (updated == 1)
            return true;

        // Inventory has already been released for an expired order. A late confirmation needs reconciliation.
        await attempt.Where(row => row.State == ZaloPayPaymentStates.Expired)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.State, ZaloPayPaymentStates.Review)
                .SetProperty(row => row.ProviderTransactionId, transactionId)
                .SetProperty(row => row.PaidAt, now), cancellationToken);

        return await attempt.AnyAsync(row => row.ProviderTransactionId == transactionId, cancellationToken);
    }

    public async Task ReconcileDueAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled)
            return;

        var now = clock.GetUtcNow().UtcDateTime;
        var due = db.ZaloPayPayments.Where(payment => payment.State == ZaloPayPaymentStates.Pending &&
            payment.NextQueryAt <= now && (payment.StartedAt != null || payment.ExpiresAt <= now));
        var payments = await due.AsNoTracking().OrderBy(payment => payment.NextQueryAt)
            .Take(20).ToListAsync(cancellationToken);

        foreach (var payment in payments)
        {
            var claimed = await due.Where(row => row.OrderId == payment.OrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.NextQueryAt, now.AddMinutes(1)), cancellationToken);
            if (claimed == 0)
                continue;

            if (payment.StartedAt is null)
            {
                await orders.ExpireZaloPayAsync(payment.OrderId, cancellationToken);
                continue;
            }

            try
            {
                var status = await gateway.QueryAsync(payment.AppTransactionId, cancellationToken);
                if (status.ReturnCode == 1)
                {
                    var applied = await ConfirmAsync(payment.AppTransactionId, status.Amount, status.ProviderTransactionId, cancellationToken);
                    if (!applied)
                        logger.LogWarning("ZaloPay reported an inconsistent result for order {OrderId}.", payment.OrderId);
                }
                else if (status.CannotBePaid && now >= payment.ExpiresAt + FinalQueryGrace)
                {
                    await orders.ExpireZaloPayAsync(payment.OrderId, cancellationToken);
                }
            }
            catch (Exception exception) when (IsGatewayFailure(exception, cancellationToken))
            {
                logger.LogWarning("ZaloPay status is temporarily unavailable for order {OrderId}.", payment.OrderId);
            }
        }
    }

    private static bool IsGatewayFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or JsonException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested;
}

public sealed class ZaloPayReconciliationWorker(IServiceScopeFactory scopes, ILogger<ZaloPayReconciliationWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ZaloPayCheckout>().ReconcileDueAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Unable to reconcile pending ZaloPay payments.");
            }
        }
    }
}
