namespace LUMI_Candle.Models.Database;

public static class VoucherDiscountTypes
{
    public const string Percent = "percent";
    public const string Fixed = "fixed";
    public const string FreeShipping = "free_shipping";
}

public static class VoucherAudiences
{
    public const string All = "all";
    public const string NewCustomer = "new_customer";
    public const string Loyal = "loyal";
}

public sealed class Voucher
{
    public int VoucherId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DiscountType { get; set; } = VoucherDiscountTypes.Percent;
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal MinOrderSubtotal { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int? UsageLimit { get; set; }
    public int PerCustomerLimit { get; set; } = 1;
    public int UsedCount { get; set; }
    public string Audience { get; set; } = VoucherAudiences.All;
    public bool RequiresLogin { get; set; } = true;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class VoucherRedemption
{
    public int VoucherRedemptionId { get; set; }
    public int VoucherId { get; set; }
    public int OrderId { get; set; }
    public Voucher Voucher { get; set; } = null!;
    public Order Order { get; set; } = null!;
    public string? CustomerUserId { get; set; }
    public string? PhoneNormalized { get; set; }
    public decimal DiscountAmount { get; set; }
    public bool IsSandbox { get; set; }
    public DateTime RedeemedAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
}
