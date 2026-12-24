using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Data;

public sealed partial class ApplicationDbContext
{
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherRedemption> VoucherRedemptions => Set<VoucherRedemption>();

    private static void ConfigureVouchers(ModelBuilder modelBuilder)
    {
        var vouchers = modelBuilder.Entity<Voucher>();
        vouchers.ToTable("Vouchers", table =>
        {
            table.HasCheckConstraint("CK_Vouchers_Discount",
                "\"DiscountType\" IN ('percent', 'fixed', 'free_shipping') AND \"DiscountValue\" >= 0 AND " +
                "(\"DiscountType\" <> 'percent' OR \"DiscountValue\" BETWEEN 1 AND 100) AND " +
                "(\"MaxDiscountAmount\" IS NULL OR (\"DiscountType\" = 'percent' AND \"MaxDiscountAmount\" >= 0))");
            table.HasCheckConstraint("CK_Vouchers_Dates", "\"EndsAt\" > \"StartsAt\"");
            table.HasCheckConstraint("CK_Vouchers_Usage",
                "\"MinOrderSubtotal\" >= 0 AND \"PerCustomerLimit\" >= 1 AND \"UsedCount\" >= 0 AND " +
                "(\"UsageLimit\" IS NULL OR \"UsageLimit\" >= 1)");
            table.HasCheckConstraint("CK_Vouchers_LoginForAudience",
                "\"Audience\" IN ('all', 'new_customer', 'loyal') AND (\"Audience\" = 'all' OR \"RequiresLogin\" = TRUE)");
        });
        vouchers.HasKey(voucher => voucher.VoucherId);
        vouchers.HasIndex(voucher => voucher.Code).IsUnique();
        vouchers.HasIndex(voucher => new { voucher.IsActive, voucher.EndsAt });
        vouchers.Property(voucher => voucher.Code).HasMaxLength(32).IsRequired();
        vouchers.Property(voucher => voucher.Name).HasMaxLength(120).UseCollation("lumi_ci").IsRequired();
        vouchers.Property(voucher => voucher.DiscountType).HasMaxLength(16).IsRequired();
        vouchers.Property(voucher => voucher.Audience).HasMaxLength(16).IsRequired();
        vouchers.Property(voucher => voucher.StartsAt).HasConversion<UtcTicksConverter>();
        vouchers.Property(voucher => voucher.EndsAt).HasConversion<UtcTicksConverter>();
        vouchers.Property(voucher => voucher.DiscountValue).HasPrecision(18, 0);
        vouchers.Property(voucher => voucher.MinOrderSubtotal).HasPrecision(18, 0);
        vouchers.Property(voucher => voucher.MaxDiscountAmount).HasPrecision(18, 0);
        vouchers.Property(voucher => voucher.RowVersion).IsRowVersion().HasDefaultValueSql("int8send(nextval('public.lumi_row_version_seq'))");

        var redemptions = modelBuilder.Entity<VoucherRedemption>();
        redemptions.ToTable("VoucherRedemptions", table => table.HasCheckConstraint(
            "CK_VoucherRedemptions_Discount", "\"DiscountAmount\" >= 0"));
        redemptions.HasKey(redemption => redemption.VoucherRedemptionId);
        redemptions.HasOne(redemption => redemption.Voucher).WithMany().HasForeignKey(redemption => redemption.VoucherId)
            .OnDelete(DeleteBehavior.Restrict);
        redemptions.HasOne(redemption => redemption.Order).WithOne(order => order.VoucherRedemption)
            .HasForeignKey<VoucherRedemption>(redemption => redemption.OrderId).OnDelete(DeleteBehavior.Restrict);
        redemptions.HasIndex(redemption => new { redemption.VoucherId, redemption.IsSandbox, redemption.CustomerUserId })
            .HasFilter("\"ReleasedAt\" IS NULL");
        redemptions.HasIndex(redemption => new { redemption.VoucherId, redemption.IsSandbox, redemption.PhoneNormalized })
            .HasFilter("\"ReleasedAt\" IS NULL");
        redemptions.Property(redemption => redemption.CustomerUserId).HasMaxLength(450);
        redemptions.Property(redemption => redemption.PhoneNormalized).HasMaxLength(20);
        redemptions.Property(redemption => redemption.DiscountAmount).HasPrecision(18, 0);
    }
}
