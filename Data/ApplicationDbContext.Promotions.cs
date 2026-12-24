using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Data;

public sealed partial class ApplicationDbContext
{
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<PromotionItem> PromotionItems => Set<PromotionItem>();

    private static void ConfigurePromotions(ModelBuilder modelBuilder)
    {
        var promotion = modelBuilder.Entity<Promotion>();
        promotion.ToTable("Promotions", table =>
        {
            table.HasCheckConstraint("CK_Promotions_Kind", "\"Kind\" IN ('normal', 'seasonal', 'flash')");
            table.HasCheckConstraint("CK_Promotions_Interval",
                "(\"EndsAt\" IS NOT NULL AND \"EndsAt\" > \"StartsAt\") OR (\"EndsAt\" IS NULL AND \"Kind\" = 'normal')");
            table.HasCheckConstraint("CK_Promotions_Scope",
                "(\"Scope\" = 'selected' AND \"AllProductsPercent\" IS NULL AND \"AllProductsQuantityLimit\" IS NULL AND \"AllProductsPerCustomerLimit\" IS NULL) OR " +
                "(\"Scope\" = 'all_products' AND \"AllProductsPercent\" IS NOT NULL AND \"AllProductsPercent\" BETWEEN 1 AND 90 " +
                "AND (\"AllProductsQuantityLimit\" IS NULL OR (\"Kind\" = 'flash' AND \"AllProductsQuantityLimit\" >= 1)) " +
                "AND (\"AllProductsPerCustomerLimit\" IS NULL OR \"AllProductsPerCustomerLimit\" >= 1))");
        });
        promotion.Property(x => x.Name).HasMaxLength(120).UseCollation("lumi_ci").IsRequired();
        promotion.Property(x => x.Kind).HasMaxLength(16).IsRequired();
        promotion.Property(x => x.Scope).HasMaxLength(16).IsRequired();
        promotion.Property(x => x.StartsAt).HasConversion<UtcTicksConverter>();
        promotion.Property(x => x.EndsAt).HasConversion<UtcTicksConverter>();
        promotion.Property(x => x.AllProductsPercent).HasPrecision(5, 2);
        promotion.Property(x => x.RowVersion).IsRowVersion().HasDefaultValueSql("int8send(nextval('public.lumi_row_version_seq'))");
        promotion.HasIndex(x => new { x.IsActive, x.StartsAt, x.EndsAt });

        var item = modelBuilder.Entity<PromotionItem>();
        item.ToTable("PromotionItems", table => table.HasCheckConstraint("CK_PromotionItems_Amounts",
            "\"SalePrice\" > 0 AND (\"QuantityLimit\" IS NULL OR \"QuantityLimit\" >= 1) " +
            "AND (\"PerCustomerLimit\" IS NULL OR \"PerCustomerLimit\" >= 1)"));
        item.Property(x => x.SalePrice).HasPrecision(18, 0);
        item.HasIndex(x => new { x.PromotionId, x.VariantId }).IsUnique();
        item.HasOne(x => x.Promotion).WithMany(x => x.Items).HasForeignKey(x => x.PromotionId);
        item.HasOne(x => x.Variant).WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);

        var orderItems = modelBuilder.Entity<OrderItem>();
        orderItems.Property(x => x.OriginalUnitPrice).HasPrecision(18, 0);
        orderItems.Property(x => x.PromotionNameSnapshot).HasMaxLength(120);
        orderItems.HasIndex(x => new { x.OrderId, x.VariantId, x.PromotionId }).IsUnique().AreNullsDistinct(false);
        orderItems.HasIndex(x => new { x.PromotionId, x.VariantId });
        orderItems.HasOne<Promotion>().WithMany().HasForeignKey(x => x.PromotionId).OnDelete(DeleteBehavior.Restrict);
    }
}
