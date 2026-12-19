using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Vouchers;

internal static class VoucherDemoData
{
    internal const string Command = "--seed-demo-vouchers";

    internal static async Task<int> SeedAsync(ApplicationDbContext database, TimeProvider clock)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var examples = new[]
        {
            Sample("LUMI15", "Mừng Giáng sinh", VoucherDiscountTypes.Percent, 15m, 80_000m, 300_000m,
                VoucherAudiences.All, true, now.AddDays(-3), now.AddDays(15), 200),
            Sample("FREESHIP30", "Ưu đãi phí giao", VoucherDiscountTypes.FreeShipping, 30_000m, null, 250_000m,
                VoucherAudiences.All, false, now.AddDays(-1), now.AddDays(14), 300),
            Sample("NEN50K", "Ưu đãi khách thân thiết", VoucherDiscountTypes.Fixed, 50_000m, null, 600_000m,
                VoucherAudiences.Loyal, true, now.AddDays(-2), now.AddDays(16), 100),
            Sample("TET2027", "Đón Tết Đinh Mùi", VoucherDiscountTypes.Percent, 20m, 100_000m, 400_000m,
                VoucherAudiences.All, true, now.AddDays(10), now.AddDays(31), 500),
            Sample("FLASH12", "Ưu đãi chớp nhoáng", VoucherDiscountTypes.Percent, 25m, 60_000m, 200_000m,
                VoucherAudiences.All, false, now.AddDays(-1), now.AddDays(1), 1),
            Sample("NOEL2025", "Giáng sinh 2025", VoucherDiscountTypes.Percent, 10m, null, 250_000m,
                VoucherAudiences.All, true, now.AddDays(-20), now.AddDays(-4), 400)
        };
        var codes = examples.Select(voucher => voucher.Code).ToArray();
        var existing = (await database.Vouchers.Where(voucher => codes.Contains(voucher.Code))
            .Select(voucher => voucher.Code).ToListAsync()).ToHashSet(StringComparer.Ordinal);
        var pending = examples.Where(voucher => !existing.Contains(voucher.Code)).ToArray();
        database.Vouchers.AddRange(pending);
        await database.SaveChangesAsync();
        return pending.Length;

        Voucher Sample(string code, string name, string type, decimal value, decimal? maximum, decimal minimum,
            string audience, bool requiresLogin, DateTime startsAt, DateTime endsAt, int limit) =>
            new()
            {
                Code = code, Name = name, DiscountType = type, DiscountValue = value, MaxDiscountAmount = maximum,
                MinOrderSubtotal = minimum, Audience = audience, RequiresLogin = requiresLogin,
                StartsAt = startsAt, EndsAt = endsAt, UsageLimit = limit, PerCustomerLimit = 1, IsActive = true,
                CreatedAt = now, UpdatedAt = now
            };
    }
}
