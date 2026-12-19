using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Vouchers;

public sealed record VoucherContext(
    string? CustomerUserId, string? PhoneNormalized, decimal Subtotal, decimal? ShippingFee,
    string PaymentMethod = OrderPaymentMethods.Cod);

public sealed record VoucherEvaluation(string? Error, string Message, decimal? Discount = null, decimal? MissingAmount = null)
{
    public bool Ok => Error is null;
}

public sealed record VoucherOffer(string Code, string Name, string DiscountType, string Badge, string Summary,
    DateTime ExpiresAt, decimal? Discount, decimal? MissingAmount, int ProgressPercent, bool RequiresLogin);

public sealed record VoucherOffers(IReadOnlyList<VoucherOffer> Eligible, IReadOnlyList<VoucherOffer> Ineligible,
    IReadOnlyList<VoucherOffer> LoginRequired);

public sealed class VoucherRejectedException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

public sealed partial class VoucherService(ApplicationDbContext db, TimeProvider clock)
{
    internal const int LoyalOrderCount = 2;

    public static string? NormalizeCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    internal static bool IsValidCode(string code) => CodePattern().IsMatch(code);

    public async Task<VoucherEvaluation> EvaluateAsync(string? code, VoucherContext context, CancellationToken cancellationToken)
    {
        code = NormalizeCode(code);
        if (code is null || !IsValidCode(code))
            return MissingVoucher(code);

        var voucher = await db.Vouchers.AsNoTracking().SingleOrDefaultAsync(row => row.Code == code, cancellationToken);
        if (voucher is not { IsActive: true })
            return MissingVoucher(code);

        var usage = await GetUsageAsync([voucher.VoucherId], context, cancellationToken);
        var completedOrderCount = await CountCompletedOrdersAsync(context.CustomerUserId, cancellationToken);
        return Evaluate(voucher, context, usage.GetValueOrDefault(voucher.VoucherId), completedOrderCount, UtcNow);
    }

    public async Task<VoucherOffers> GetAvailableAsync(VoucherContext context, CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var vouchers = await db.Vouchers.AsNoTracking()
            .Where(row => row.IsActive && row.StartsAt <= now && row.EndsAt > now)
            .OrderBy(row => row.EndsAt).ThenBy(row => row.Code).ToListAsync(cancellationToken);
        var usage = await GetUsageAsync(vouchers.Select(voucher => voucher.VoucherId).ToArray(), context, cancellationToken);
        var completedOrderCount = await CountCompletedOrdersAsync(context.CustomerUserId, cancellationToken);

        var eligible = new List<VoucherOffer>();
        var ineligible = new List<VoucherOffer>();
        var loginRequired = new List<VoucherOffer>();
        foreach (var voucher in vouchers)
        {
            var counts = usage.GetValueOrDefault(voucher.VoucherId);
            if (!MatchesAudience(voucher, context, completedOrderCount) ||
                counts.Total >= voucher.UsageLimit || counts.Customer >= voucher.PerCustomerLimit)
                continue;

            var evaluation = Evaluate(voucher, context, counts, completedOrderCount, now);
            var offer = new VoucherOffer(voucher.Code, voucher.Name, voucher.DiscountType,
                voucher.DiscountType switch
                {
                    VoucherDiscountTypes.Percent => $"{voucher.DiscountValue:0}%",
                    VoucherDiscountTypes.FreeShipping => "Phí giao",
                    _ when voucher.DiscountValue is >= 1_000m and <= 999_000m && voucher.DiscountValue % 1_000m == 0 => $"{voucher.DiscountValue / 1_000m:0}K",
                    _ => Money(voucher.DiscountValue)
                },
                OfferSummary(voucher),
                DateTime.SpecifyKind(voucher.EndsAt, DateTimeKind.Utc),
                evaluation.Discount, evaluation.MissingAmount,
                voucher.MinOrderSubtotal == 0 ? 100 :
                    (int)Math.Min(100, decimal.Floor(context.Subtotal * 100m / voucher.MinOrderSubtotal)),
                voucher.RequiresLogin);
            if (evaluation.Ok)
                eligible.Add(offer);
            else if (evaluation.Error == "voucher_min_order")
                ineligible.Add(offer);
            else if (evaluation.Error == "voucher_login_required")
                loginRequired.Add(offer);
        }
        return new VoucherOffers(eligible, ineligible, loginRequired);
    }

    // The checkout transaction contains the order, stock adjustment, and redemption.
    // The voucher row lock serializes limits for distinct checkout request IDs too.
    internal async Task ReserveAsync(Order order, string code, decimal? expectedDiscount, CancellationToken cancellationToken)
    {
        if (!IsValidCode(code))
            throw Reject(MissingVoucher(code));

        RequireTransaction();
        var completedOrderCount = await CountCompletedOrdersAsync(order.CustomerUserId, cancellationToken);
        var voucher = await db.Vouchers.FromSqlInterpolated(
                $"SELECT * FROM [Vouchers] WITH (UPDLOCK, HOLDLOCK) WHERE [Code] = {code}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (voucher is not { IsActive: true })
            throw Reject(MissingVoucher(code));

        var context = new VoucherContext(order.CustomerUserId, order.PhoneNormalized, order.Subtotal,
            order.ShippingFee, order.PaymentMethod);
        var usage = await GetUsageAsync([voucher.VoucherId], context, cancellationToken);
        var now = UtcNow;
        var result = Evaluate(voucher, context, usage.GetValueOrDefault(voucher.VoucherId), completedOrderCount, now);
        if (!result.Ok)
            throw Reject(result);
        if (order.CustomerUserId is null && order.PhoneNormalized is null)
            throw new VoucherRejectedException("voucher_phone_required", "Nhập số điện thoại nhận hàng hợp lệ để dùng mã giảm giá.");
        if (result.Discount is not decimal discount)
            throw new VoucherRejectedException("voucher_shipping_required", "Chọn phương thức giao hàng để áp dụng mã giảm phí giao.");
        if (expectedDiscount is decimal expected && expected != discount)
            throw new VoucherRejectedException("voucher_discount_changed", "Mức giảm vừa thay đổi. Vui lòng kiểm tra lại trước khi đặt hàng.");

        order.VoucherCode = code;
        order.DiscountAmount = discount;
        order.VoucherRedemption = new VoucherRedemption
        {
            VoucherId = voucher.VoucherId,
            CustomerUserId = order.CustomerUserId,
            PhoneNormalized = order.PhoneNormalized,
            DiscountAmount = discount,
            IsSandbox = order.PaymentMethod == OrderPaymentMethods.ZaloPay,
            RedeemedAt = now
        };
        if (order.PaymentMethod == OrderPaymentMethods.Cod)
        {
            await db.Vouchers.Where(row => row.VoucherId == voucher.VoucherId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.UsedCount, row => row.UsedCount + 1), cancellationToken);
        }
    }

    internal async Task ReleaseAsync(Order order, CancellationToken cancellationToken)
    {
        if (order.VoucherCode is null)
            return;

        RequireTransaction();
        var voucher = await db.Vouchers.FromSqlInterpolated(
                $"SELECT * FROM [Vouchers] WITH (UPDLOCK, HOLDLOCK) WHERE [Code] = {order.VoucherCode}")
            .AsNoTracking().SingleAsync(cancellationToken);
        var releasedAt = UtcNow;
        var affected = await db.VoucherRedemptions.Where(row =>
                row.OrderId == order.OrderId && row.VoucherId == voucher.VoucherId && row.ReleasedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ReleasedAt, releasedAt), cancellationToken);
        if (affected == 1 && order.PaymentMethod == OrderPaymentMethods.Cod)
        {
            await db.Vouchers.Where(row => row.VoucherId == voucher.VoucherId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.UsedCount, row => row.UsedCount - 1), cancellationToken);
        }
    }

    private static VoucherEvaluation Evaluate(Voucher voucher, VoucherContext context, Usage usage,
        int completedOrderCount, DateTime now)
    {
        if (!voucher.IsActive)
            return MissingVoucher(voucher.Code);
        if (now < voucher.StartsAt)
            return new("voucher_not_started", $"Mã bắt đầu áp dụng từ {VietnamDate(voucher.StartsAt)}.");
        if (now >= voucher.EndsAt)
            return new("voucher_expired", $"Mã đã hết hạn vào {VietnamDate(voucher.EndsAt)}.");
        if (voucher.RequiresLogin && context.CustomerUserId is null)
            return new("voucher_login_required", $"Mã {voucher.Code} chỉ dành cho thành viên. Vui lòng đăng nhập để sử dụng.");
        if (context.Subtotal < voucher.MinOrderSubtotal)
        {
            var missing = voucher.MinOrderSubtotal - context.Subtotal;
            return new("voucher_min_order",
                $"Mã áp dụng cho đơn từ {Money(voucher.MinOrderSubtotal)}. Bạn cần mua thêm {Money(missing)}.",
                MissingAmount: missing);
        }
        if (usage.Total >= voucher.UsageLimit)
            return new("voucher_used_up", $"Mã đã hết lượt sử dụng ({usage.Total}/{voucher.UsageLimit}).");
        if (usage.Customer >= voucher.PerCustomerLimit)
            return new("voucher_customer_limit", context.CustomerUserId is null
                ? $"Số điện thoại này đã dùng hết lượt cho mã {voucher.Code}."
                : "Bạn đã dùng hết lượt cho mã này.");
        if (!MatchesAudience(voucher, context, completedOrderCount))
            return new("voucher_audience", voucher.Audience == VoucherAudiences.Loyal
                ? "Mã chỉ dành cho khách hàng thân thiết."
                : "Mã chỉ dành cho khách hàng mới.");

        var discount = CalculateDiscount(voucher, context.Subtotal, context.ShippingFee);
        return new(null, discount is decimal amount
            ? $"Đã áp dụng {voucher.Code}, giảm {Money(amount)}."
            : $"Giảm tối đa {Money(voucher.DiscountValue)} phí giao, tính ở bước thanh toán.", discount);
    }

    public static decimal? CalculateDiscount(Voucher voucher, decimal subtotal, decimal? shippingFee) =>
        voucher.DiscountType switch
        {
            VoucherDiscountTypes.Percent => Math.Min(decimal.Floor(subtotal * voucher.DiscountValue / 100m),
                voucher.MaxDiscountAmount ?? subtotal),
            VoucherDiscountTypes.Fixed => Math.Min(voucher.DiscountValue, subtotal),
            VoucherDiscountTypes.FreeShipping => shippingFee is decimal fee ? Math.Min(voucher.DiscountValue, fee) : null,
            _ => throw new ArgumentOutOfRangeException(nameof(voucher))
        };

    private async Task<Dictionary<int, Usage>> GetUsageAsync(int[] ids, VoucherContext context, CancellationToken cancellationToken)
    {
        if (ids.Length == 0)
            return [];

        var isSandbox = context.PaymentMethod == OrderPaymentMethods.ZaloPay;
        return await db.VoucherRedemptions.AsNoTracking()
            .Where(row => ids.Contains(row.VoucherId) && row.ReleasedAt == null && row.IsSandbox == isSandbox)
            .GroupBy(row => row.VoucherId)
            .Select(group => new
            {
                VoucherId = group.Key,
                Total = group.Count(),
                Customer = group.Sum(row =>
                    (context.CustomerUserId != null && row.CustomerUserId == context.CustomerUserId) ||
                    (context.PhoneNormalized != null && row.PhoneNormalized == context.PhoneNormalized) ? 1 : 0)
            }).ToDictionaryAsync(row => row.VoucherId, row => new Usage(row.Total, row.Customer), cancellationToken);
    }

    private Task<int> CountCompletedOrdersAsync(string? userId, CancellationToken cancellationToken) =>
        userId is null ? Task.FromResult(0) : db.Orders.CountAsync(order =>
            order.CustomerUserId == userId && order.Status == OrderStatuses.Completed &&
            order.PaymentMethod == OrderPaymentMethods.Cod, cancellationToken);

    private static bool MatchesAudience(Voucher voucher, VoucherContext context, int completedOrderCount) =>
        voucher.Audience switch
        {
            VoucherAudiences.All => true,
            VoucherAudiences.NewCustomer => context.CustomerUserId is not null && completedOrderCount == 0,
            VoucherAudiences.Loyal => context.CustomerUserId is not null && completedOrderCount >= LoyalOrderCount,
            _ => false
        };

    private static VoucherEvaluation MissingVoucher(string? code) => new("voucher_not_found",
        code is not null && IsValidCode(code)
            ? $"Mã {code} không tồn tại. Vui lòng kiểm tra lại."
            : "Mã giảm giá không hợp lệ. Vui lòng kiểm tra lại.");

    private static VoucherRejectedException Reject(VoucherEvaluation evaluation) =>
        new(evaluation.Error!, evaluation.Message);

    private static string OfferSummary(Voucher voucher) => voucher.DiscountType switch
    {
        VoucherDiscountTypes.Percent => voucher.MaxDiscountAmount is decimal max
            ? $"Giảm {voucher.DiscountValue:0}%, tối đa {Money(max)}."
            : $"Giảm {voucher.DiscountValue:0}%.",
        VoucherDiscountTypes.FreeShipping => $"Giảm tối đa {Money(voucher.DiscountValue)} phí giao.",
        _ => $"Giảm {Money(voucher.DiscountValue)} tiền hàng."
    };

    private static string VietnamDate(DateTime utc) => utc.AddHours(7).ToString("dd/MM/yyyy");
    internal static string Money(decimal amount) =>
        amount.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + "đ";

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Voucher redemption requires a checkout transaction.");
    }

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
    private readonly record struct Usage(int Total, int Customer);

    [GeneratedRegex("^[A-Z0-9-]{3,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
