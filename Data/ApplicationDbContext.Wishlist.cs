using LUMI_Candle.Models.Database;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Data;

public sealed partial class ApplicationDbContext
{
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();

    private static void ConfigureWishlist(ModelBuilder modelBuilder)
    {
        var items = modelBuilder.Entity<WishlistItem>();
        items.ToTable("WishlistItems");
        items.HasKey(item => item.WishlistItemId);
        items.HasIndex(item => new { item.CustomerUserId, item.ProductId }).IsUnique();
        items.HasIndex(item => item.ProductId);
        items.Property(item => item.CustomerUserId).HasMaxLength(450);
        items.Property(item => item.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        items.HasOne(item => item.CustomerUser).WithMany().HasForeignKey(item => item.CustomerUserId)
            .OnDelete(DeleteBehavior.Cascade);
        items.HasOne(item => item.Product).WithMany().HasForeignKey(item => item.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
