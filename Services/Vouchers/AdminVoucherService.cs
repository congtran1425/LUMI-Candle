using System.Globalization;
using System.Text.Json.Serialization;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Vouchers;

public sealed record AdminVoucherInput(
    string? Code, string? Name, string? DiscountType,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] decimal DiscountValue,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] decimal? MaxDiscountAmount,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] decimal MinOrderSubtotal,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, int? UsageLimit, int PerCustomerLimit,
    string? Audience, bool RequiresLogin = true, bool IsActive = true, string? RowVersion = null);

public sealed class VoucherAdminValidationException(Dictionary<string, string> errors) : Exception
{
    public Dictionary<string, string> Errors { get; } = errors;
}

public sealed class VoucherAdminConflictException(string message) : Exception(message);

public sealed class AdminVoucherService(ApplicationDbContext db, TimeProvider clock)
{
    private const int PageSize = 20;
    private const string Active = "active";
    private const string Scheduled = "scheduled";
    private const string Expired = "expired";
    private const string Exhausted = "exhausted";
    private const string Disabled = "disabled";
    private const string Ended = "ended";

    public async Task<object> ListAsync(string? status, string? keyword, string? type, string? sort, int page,
        CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var query = db.Vouchers.AsNoTracking();
        var term = keyword?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            term = term[..Math.Min(term.Length, 120)];
            var codeTerm = term.ToUpperInvariant();
            query = query.Where(voucher => voucher.Code.Contains(codeTerm) ||
                PostgresDatabase.Fold(EF.Functions.Collate(voucher.Name, "C")).Contains(PostgresDatabase.Fold(term)));
        }
        if (type is VoucherDiscountTypes.Percent or VoucherDiscountTypes.Fixed or VoucherDiscountTypes.FreeShipping)
            query = query.Where(voucher => voucher.DiscountType == type);

        var labeled = query.Select(voucher => new
        {
            Voucher = voucher,
            State = !voucher.IsActive ? Disabled :
                voucher.EndsAt <= now ? Expired :
                voucher.UsageLimit != null && voucher.UsedCount >= voucher.UsageLimit ? Exhausted :
                voucher.StartsAt > now ? Scheduled : Active
        });
        var counts = await labeled.GroupBy(row => row.State).Select(group => new { group.Key, Value = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Value, cancellationToken);
        var statusCounts = new Dictionary<string, int>
        {
            ["all"] = counts.Values.Sum(),
            [Active] = counts.GetValueOrDefault(Active),
            [Scheduled] = counts.GetValueOrDefault(Scheduled),
            [Ended] = counts.GetValueOrDefault(Expired) + counts.GetValueOrDefault(Exhausted),
            [Disabled] = counts.GetValueOrDefault(Disabled)
        };

        var selected = status is not null && statusCounts.ContainsKey(status) ? status : "all";
        if (selected == Ended)
            labeled = labeled.Where(row => row.State == Expired || row.State == Exhausted);
        else if (selected != "all")
            labeled = labeled.Where(row => row.State == selected);

        var total = statusCounts[selected];
        var pageCount = Math.Max(1, (total + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pageCount);
        var sorted = sort switch
        {
            "expiry" => labeled.OrderBy(row => row.Voucher.EndsAt),
            "used" => labeled.OrderByDescending(row => row.Voucher.UsedCount),
            _ => labeled.OrderByDescending(row => row.Voucher.CreatedAt)
        };
        var data = await sorted.ThenByDescending(row => row.Voucher.VoucherId)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(row => new
            {
                row.Voucher, row.State,
                HasRedemptions = db.VoucherRedemptions.Any(redemption => redemption.VoucherId == row.Voucher.VoucherId)
            }).ToListAsync(cancellationToken);

        var since = now.AddDays(-30);
        var statistics = await db.VoucherRedemptions.AsNoTracking().Where(redemption => redemption.ReleasedAt == null &&
                redemption.Order.Status != OrderStatuses.Cancelled && !redemption.IsSandbox)
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Recent = group.Sum(row => row.RedeemedAt >= since ? 1 : 0),
                Discount = group.Sum(row => row.DiscountAmount),
                Revenue = group.Sum(row => row.Order.TotalAmount ?? row.Order.Subtotal - row.DiscountAmount)
            }).SingleOrDefaultAsync(cancellationToken);
        var activeCount = await db.Vouchers.CountAsync(voucher => voucher.IsActive &&
            voucher.StartsAt <= now && voucher.EndsAt > now &&
            (voucher.UsageLimit == null || voucher.UsedCount < voucher.UsageLimit), cancellationToken);

        return new
        {
            items = data.Select(row => ToJson(row.Voucher, row.State, row.HasRedemptions)),
            counts = statusCounts, page, pageCount, total,
            stats = new
            {
                active = activeCount,
                recent = statistics?.Recent ?? 0,
                discount = Money(statistics?.Discount ?? 0),
                revenue = Money(statistics?.Revenue ?? 0)
            }
        };
    }

    public async Task<object?> GetAsync(int id, CancellationToken cancellationToken)
    {
        var data = await db.Vouchers.AsNoTracking().Where(voucher => voucher.VoucherId == id)
            .Select(voucher => new
            {
                Voucher = voucher,
                HasRedemptions = db.VoucherRedemptions.Any(redemption => redemption.VoucherId == id)
            }).SingleOrDefaultAsync(cancellationToken);
        return data is null ? null : ToJson(data.Voucher, GetState(data.Voucher, UtcNow), data.HasRedemptions);
    }

    public async Task<int> SaveAsync(int? id, AdminVoucherInput input, CancellationToken cancellationToken)
    {
        var code = Validate(input);
        var now = UtcNow;
        Voucher voucher;
        if (id is int existingId)
        {
            voucher = await FindAsync(existingId, cancellationToken);
            EnsureCurrent(voucher, input.RowVersion);
            var used = await db.VoucherRedemptions.AnyAsync(row => row.VoucherId == existingId, cancellationToken);
            if (used && (voucher.Code != code || voucher.DiscountType != input.DiscountType ||
                voucher.DiscountValue != input.DiscountValue || voucher.MaxDiscountAmount != input.MaxDiscountAmount ||
                voucher.MinOrderSubtotal != input.MinOrderSubtotal || voucher.Audience != input.Audience))
            {
                throw new VoucherAdminConflictException("Mã đã có lượt dùng. Bạn có thể chỉnh tên, thời hạn, giới hạn lượt, yêu cầu đăng nhập hoặc trạng thái.");
            }
        }
        else
        {
            voucher = new Voucher { CreatedAt = now };
            db.Vouchers.Add(voucher);
        }

        voucher.Code = code;
        voucher.Name = input.Name!.Trim();
        voucher.DiscountType = input.DiscountType!;
        voucher.DiscountValue = input.DiscountValue;
        voucher.MaxDiscountAmount = input.MaxDiscountAmount;
        voucher.MinOrderSubtotal = input.MinOrderSubtotal;
        voucher.StartsAt = input.StartsAt!.Value.UtcDateTime;
        voucher.EndsAt = input.EndsAt!.Value.UtcDateTime;
        voucher.UsageLimit = input.UsageLimit;
        voucher.PerCustomerLimit = input.PerCustomerLimit;
        voucher.Audience = input.Audience!;
        voucher.RequiresLogin = input.RequiresLogin || voucher.Audience != VoucherAudiences.All;
        voucher.IsActive = input.IsActive;
        voucher.UpdatedAt = now;
        await SaveChangesAsync(cancellationToken);
        return voucher.VoucherId;
    }

    public async Task ToggleAsync(int id, bool isActive, string? rowVersion, CancellationToken cancellationToken)
    {
        var voucher = await FindAsync(id, cancellationToken);
        EnsureCurrent(voucher, rowVersion);
        voucher.IsActive = isActive;
        voucher.UpdatedAt = UtcNow;
        await SaveChangesAsync(cancellationToken);
    }

    public async Task<int> DuplicateAsync(int id, CancellationToken cancellationToken)
    {
        var voucher = await db.Vouchers.AsNoTracking().SingleOrDefaultAsync(row => row.VoucherId == id, cancellationToken)
            ?? throw new KeyNotFoundException();
        var prefix = voucher.Code[..Math.Min(voucher.Code.Length, 22)];
        var copiedCodes = (await db.Vouchers.AsNoTracking()
            .Where(row => row.Code.StartsWith(prefix + "-COPY"))
            .Select(row => row.Code).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var code = prefix + "-COPY";
        for (var number = 2; copiedCodes.Contains(code); number++)
            code = $"{prefix}-COPY{number}";

        var copy = new Voucher
        {
            Code = code, Name = voucher.Name, DiscountType = voucher.DiscountType,
            DiscountValue = voucher.DiscountValue, MaxDiscountAmount = voucher.MaxDiscountAmount,
            MinOrderSubtotal = voucher.MinOrderSubtotal, StartsAt = voucher.StartsAt, EndsAt = voucher.EndsAt,
            UsageLimit = voucher.UsageLimit, PerCustomerLimit = voucher.PerCustomerLimit, Audience = voucher.Audience,
            RequiresLogin = voucher.RequiresLogin, CreatedAt = UtcNow, UpdatedAt = UtcNow, IsActive = false
        };
        db.Vouchers.Add(copy);
        await SaveChangesAsync(cancellationToken);
        return copy.VoucherId;
    }

    private async Task<Voucher> FindAsync(int id, CancellationToken cancellationToken) =>
        await db.Vouchers.SingleOrDefaultAsync(row => row.VoucherId == id, cancellationToken) ??
        throw new KeyNotFoundException();

    private static string Validate(AdminVoucherInput input)
    {
        var errors = new Dictionary<string, string>();
        var code = VoucherService.NormalizeCode(input.Code);
        if (code is null || !VoucherService.IsValidCode(code))
            errors["code"] = "Mã cần 3–32 ký tự, gồm chữ A–Z, số và dấu gạch ngang.";
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 120)
            errors["name"] = "Nhập tên chương trình, tối đa 120 ký tự.";
        if (input.DiscountType is not (VoucherDiscountTypes.Percent or VoucherDiscountTypes.Fixed or VoucherDiscountTypes.FreeShipping))
            errors["discountType"] = "Chọn kiểu giảm giá.";
        if (!DatabaseMoney.IsWholeVnd(input.DiscountValue) ||
            input.DiscountType == VoucherDiscountTypes.Percent && input.DiscountValue is < 1 or > 100)
            errors["discountValue"] = "Nhập phần trăm từ 1 đến 100 hoặc số tiền VND nguyên, tùy kiểu giảm.";
        if (input.MaxDiscountAmount is decimal cap &&
            (input.DiscountType != VoucherDiscountTypes.Percent || !DatabaseMoney.IsWholeVnd(cap)))
            errors["maxDiscountAmount"] = "Mức trần phải là số tiền VND nguyên và chỉ áp dụng cho kiểu phần trăm.";
        if (!DatabaseMoney.IsWholeVnd(input.MinOrderSubtotal))
            errors["minOrderSubtotal"] = "Nhập giá trị đơn tối thiểu bằng số VND nguyên.";
        if (input.StartsAt is null)
            errors["startsAt"] = "Chọn thời gian bắt đầu.";
        if (input.EndsAt is null || input.EndsAt <= input.StartsAt)
            errors["endsAt"] = "Thời gian kết thúc phải sau thời gian bắt đầu.";
        if (input.UsageLimit is < 1)
            errors["usageLimit"] = "Tổng lượt cần từ 1 trở lên hoặc để trống.";
        if (input.PerCustomerLimit < 1)
            errors["perCustomerLimit"] = "Mỗi khách cần ít nhất 1 lượt.";
        if (input.Audience is not (VoucherAudiences.All or VoucherAudiences.NewCustomer or VoucherAudiences.Loyal))
            errors["audience"] = "Chọn đối tượng áp dụng.";
        if (errors.Count != 0)
            throw new VoucherAdminValidationException(errors);

        return code!;
    }

    private static void EnsureCurrent(Voucher voucher, string? version)
    {
        if (string.IsNullOrEmpty(version) || Convert.ToBase64String(voucher.RowVersion) != version)
            throw new VoucherAdminConflictException("Mã vừa được người khác cập nhật. Vui lòng tải lại.");
    }

    private async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new VoucherAdminConflictException("Mã vừa được người khác cập nhật. Vui lòng tải lại.");
        }
        catch (DbUpdateException exception) when (PostgresDatabase.IsUniqueViolation(exception))
        {
            throw new VoucherAdminValidationException(new() { ["code"] = "Mã giảm giá này đã tồn tại." });
        }
    }

    private static object ToJson(Voucher voucher, string state, bool hasRedemptions) => new
    {
        id = voucher.VoucherId, voucher.Code, voucher.Name, voucher.DiscountType,
        discountValue = Money(voucher.DiscountValue),
        maxDiscountAmount = voucher.MaxDiscountAmount is decimal max ? Money(max) : null,
        minOrderSubtotal = Money(voucher.MinOrderSubtotal),
        startsAt = DateTime.SpecifyKind(voucher.StartsAt, DateTimeKind.Utc),
        endsAt = DateTime.SpecifyKind(voucher.EndsAt, DateTimeKind.Utc),
        voucher.UsageLimit, voucher.PerCustomerLimit, voucher.UsedCount, voucher.Audience,
        voucher.RequiresLogin, voucher.IsActive, voucher.RowVersion, status = state, hasRedemptions
    };

    private static string GetState(Voucher voucher, DateTime now) =>
        !voucher.IsActive ? Disabled :
        voucher.EndsAt <= now ? Expired :
        voucher.UsedCount >= voucher.UsageLimit ? Exhausted :
        voucher.StartsAt > now ? Scheduled : Active;

    private static string Money(decimal amount) => amount.ToString("0", CultureInfo.InvariantCulture);

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
}
