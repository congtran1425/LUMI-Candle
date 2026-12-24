using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LUMI_Candle.Data;

public sealed partial class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<CustomerUser>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ScentGroup> ScentGroups => Set<ScentGroup>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<ZaloPayPayment> ZaloPayPayments => Set<ZaloPayPayment>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderStatusHistory> OrderStatusHistories => Set<OrderStatusHistory>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();
    public DbSet<NewsletterSubscription> NewsletterSubscriptions => Set<NewsletterSubscription>();
    public DbSet<CustomerProfile> CustomerProfiles => Set<CustomerProfile>();
    public DbSet<RelaxArticleEntry> RelaxArticles => Set<RelaxArticleEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasSequence<long>("lumi_row_version_seq");
        modelBuilder.HasPostgresExtension("unaccent");
        modelBuilder.HasCollation("lumi_ci", "und-u-ks-level2", "icu", deterministic: false);
        modelBuilder.HasDbFunction(typeof(PostgresDatabase).GetMethod(nameof(PostgresDatabase.Fold))!);
        ConfigureCustomerIdentity(modelBuilder);
        ConfigureCategories(modelBuilder);
        ConfigureScentGroups(modelBuilder);
        ConfigureProducts(modelBuilder);
        ConfigureVariants(modelBuilder);
        ConfigureOrders(modelBuilder);
        ConfigureZaloPayPayments(modelBuilder);
        ConfigureOrderItems(modelBuilder);
        ConfigureStatusHistories(modelBuilder);
        ConfigureCustomerCommunications(modelBuilder);
        ConfigureCustomerProfiles(modelBuilder);
        ConfigureRelaxArticles(modelBuilder);
        ConfigureBlog(modelBuilder);
        ConfigureProductReviews(modelBuilder);
        ConfigureWishlist(modelBuilder);
        ConfigureVouchers(modelBuilder);
        ConfigurePromotions(modelBuilder);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc),
        value => value);

    internal sealed class UtcTicksConverter() : ValueConverter<DateTime, long>(
        value => value.Ticks, value => new DateTime(value, DateTimeKind.Utc));

    private sealed class UtcDateTimeOffsetConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(
        value => value.ToUniversalTime(), value => value);

    private static void ConfigureRelaxArticles(ModelBuilder modelBuilder)
    {
        var articles = modelBuilder.Entity<RelaxArticleEntry>();
        articles.ToTable("RelaxArticles");
        articles.Property(x => x.Title).HasMaxLength(RelaxArticleEntry.TitleLimit);
        articles.Property(x => x.Slug).HasMaxLength(RelaxArticleEntry.SlugLimit);
        articles.Property(x => x.Category).HasMaxLength(RelaxArticleEntry.CategoryLimit);
        articles.Property(x => x.Excerpt).HasMaxLength(RelaxArticleEntry.ExcerptLimit);
        articles.Property(x => x.CoverPath).HasMaxLength(RelaxArticleEntry.CoverLimit);
        articles.Property(x => x.RowVersion).IsRowVersion().HasDefaultValueSql("int8send(nextval('public.lumi_row_version_seq'))");
        articles.HasIndex(x => x.Slug).IsUnique();
        articles.HasIndex(x => x.PublishedAt);
    }

    private static void ConfigureCustomerCommunications(ModelBuilder modelBuilder)
    {
        var messages = modelBuilder.Entity<ContactMessage>();
        messages.HasKey(x => x.RequestId);
        messages.Property(x => x.RequestId).ValueGeneratedNever();
        messages.Property(x => x.FullName).HasMaxLength(100);
        messages.Property(x => x.Email).HasMaxLength(254);
        messages.Property(x => x.Topic).HasMaxLength(16);
        messages.Property(x => x.Message).HasMaxLength(2000);
        messages.HasIndex(x => x.ReceivedAt);

        var subscriptions = modelBuilder.Entity<NewsletterSubscription>();
        subscriptions.HasKey(x => x.EmailKey);
        subscriptions.Property(x => x.EmailKey).HasMaxLength(254);
        subscriptions.Property(x => x.Email).HasMaxLength(254);
        subscriptions.HasIndex(x => x.RegisteredAt);
    }

    private static void ConfigureCustomerIdentity(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CustomerUser>(entity =>
        {
            entity.Property(user => user.DisplayName).HasMaxLength(100).IsRequired();
            entity.Property(user => user.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(user => user.LockReason).HasMaxLength(300);
            entity.Property(user => user.LockedByUserId).HasMaxLength(450);
            entity.HasIndex(user => user.NormalizedEmail).IsUnique()
                .HasDatabaseName("EmailIndex");
        });
    }

    private static void ConfigureCategories(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Category>();
        entity.ToTable("Categories");
        entity.HasKey(x => x.CategoryId);
        entity.Property(x => x.Name).HasMaxLength(100).UseCollation("lumi_ci").IsRequired();
        entity.HasIndex(x => x.Name).IsUnique();
        entity.Property(x => x.Description).HasMaxLength(500);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.SortOrder).HasDefaultValue(0);
        entity.Property(x => x.UpdatedAt);
    }

    private static void ConfigureScentGroups(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ScentGroup>();
        entity.ToTable("ScentGroups", table => table.HasCheckConstraint("CK_ScentGroups_ColorHex",
            "\"ColorHex\" IS NULL OR \"ColorHex\" ~ '^#[0-9A-Fa-f]{6}$'"));
        entity.HasKey(x => x.ScentGroupId);
        entity.Property(x => x.Name).HasMaxLength(100).UseCollation("lumi_ci").IsRequired();
        entity.HasIndex(x => x.Name).IsUnique();
        entity.Property(x => x.Description).HasMaxLength(500);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.SortOrder).HasDefaultValue(0);
        entity.Property(x => x.UpdatedAt);
        entity.Property(x => x.Notes).HasMaxLength(200);
        entity.Property(x => x.ColorHex).HasMaxLength(7);
    }

    private static void ConfigureProducts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Product>();
        entity.ToTable("Products");
        entity.HasKey(x => x.ProductId);
        entity.Property(x => x.SKU).HasMaxLength(50).UseCollation("lumi_ci").IsRequired();
        entity.HasIndex(x => x.SKU).IsUnique();
        entity.Property(x => x.Name).HasMaxLength(150).UseCollation("lumi_ci").IsRequired();
        entity.Property(x => x.Description);
        entity.Property(x => x.TopNotes).HasMaxLength(200);
        entity.Property(x => x.HeartNotes).HasMaxLength(200);
        entity.Property(x => x.BaseNotes).HasMaxLength(200);
        entity.Property(x => x.ImagePath).HasMaxLength(512);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt);
        entity.Property(x => x.UpdatedAt).IsConcurrencyToken();
        entity.HasOne(x => x.Category).WithMany(x => x.Products).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(x => x.ScentGroup).WithMany(x => x.Products).HasForeignKey(x => x.ScentGroupId).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureVariants(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ProductVariant>();
        entity.ToTable("ProductVariants", table =>
        {
            table.HasCheckConstraint("CK_ProductVariants_Price_NonNegative", "\"Price\" >= 0");
            table.HasCheckConstraint("CK_ProductVariants_Stock_NonNegative", "\"Stock\" >= 0");
            table.HasCheckConstraint("CK_ProductVariants_WeightGrams", "\"WeightGrams\" IS NULL OR \"WeightGrams\" BETWEEN 1 AND 5000");
            table.HasCheckConstraint("CK_ProductVariants_WickType", "\"WickType\" IS NULL OR \"WickType\" IN ('cotton', 'wood')");
        });
        entity.HasKey(x => x.VariantId);
        entity.Property(x => x.Name).HasMaxLength(100).UseCollation("lumi_ci").IsRequired();
        entity.Property(x => x.ImagePath).HasMaxLength(512);
        entity.HasIndex(x => new { x.ProductId, x.Name }).IsUnique();
        entity.HasIndex(x => new { x.ProductId, x.IsActive });
        entity.Property(x => x.WickType).HasMaxLength(16);
        entity.Property(x => x.Price).HasPrecision(18, 0);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt);
        entity.Property(x => x.RowVersion).IsRowVersion().HasDefaultValueSql("int8send(nextval('public.lumi_row_version_seq'))");
        entity.HasOne(x => x.Product).WithMany(x => x.Variants).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureOrders(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Order>();
        entity.ToTable("Orders", table =>
        {
            table.HasCheckConstraint("CK_Orders_PaymentMethod", "\"PaymentMethod\" IN ('COD', 'ZALOPAY')");
            table.HasCheckConstraint("CK_Orders_CheckoutDelivery",
                "(\"ShippingMethodCode\" IS NULL AND \"ShippingMethodName\" IS NULL AND \"PaymentMethod\" = 'COD') OR " +
                "(\"ShippingMethodCode\" IS NOT NULL AND \"ShippingMethodName\" IS NOT NULL AND \"RecipientEmail\" IS NOT NULL AND \"ShippingFee\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Orders_Status", "\"Status\" IN ('pending', 'processing', 'shipping', 'completed', 'cancelled')");
            table.HasCheckConstraint("CK_Orders_Subtotal_NonNegative", "\"Subtotal\" >= 0");
            table.HasCheckConstraint("CK_Orders_FeeAndTotal_Together", "(\"ShippingFee\" IS NULL AND \"TotalAmount\" IS NULL) OR (\"ShippingFee\" IS NOT NULL AND \"TotalAmount\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Orders_TotalAmount_Matches",
                "\"TotalAmount\" IS NULL OR (\"ShippingFee\" >= 0 AND \"TotalAmount\" = \"Subtotal\" + \"ShippingFee\" - \"DiscountAmount\")");
            table.HasCheckConstraint("CK_Orders_VoucherDiscount",
                "\"DiscountAmount\" >= 0 AND \"DiscountAmount\" <= \"Subtotal\" + COALESCE(\"ShippingFee\", 0) AND " +
                "(\"VoucherCode\" IS NOT NULL OR \"DiscountAmount\" = 0)");
        });
        entity.HasKey(x => x.OrderId);
        entity.Property(x => x.OrderCode).HasMaxLength(50).IsRequired();
        entity.HasIndex(x => x.OrderCode).IsUnique();
        entity.HasIndex(x => x.CheckoutRequestId).IsUnique();
        entity.HasIndex(x => new { x.Status, x.OrderDate });
        entity.HasIndex(x => new { x.CustomerUserId, x.OrderDate });
        entity.Property(x => x.CheckoutRequestId).IsRequired();
        entity.Property(x => x.RecipientName).HasMaxLength(150).IsRequired();
        entity.Property(x => x.Phone).HasMaxLength(20).IsRequired();
        entity.Property(x => x.PhoneNormalized).HasMaxLength(20);
        entity.HasIndex(x => new { x.PhoneNormalized, x.CustomerUserId });
        entity.Property(x => x.ShippingAddress).HasMaxLength(500).IsRequired();
        entity.Property(x => x.RecipientEmail).HasMaxLength(256);
        entity.Property(x => x.ShippingMethodCode).HasColumnType("varchar(24)");
        entity.Property(x => x.ShippingMethodName).HasMaxLength(80);
        entity.Property(x => x.OrderDate);
        entity.Property(x => x.PaymentMethod).HasColumnType("varchar(10)").HasMaxLength(10).HasDefaultValue("COD");
        entity.Property(x => x.Status).HasColumnType("varchar(16)").HasMaxLength(16).HasDefaultValue(OrderStatuses.Pending);
        entity.Property(x => x.Subtotal).HasPrecision(18, 0);
        entity.Property(x => x.ShippingFee).HasPrecision(18, 0);
        entity.Property(x => x.TotalAmount).HasPrecision(18, 0);
        entity.Property(x => x.VoucherCode).HasMaxLength(32);
        entity.Property(x => x.DiscountAmount).HasPrecision(18, 0);
        entity.Property(x => x.Note).HasMaxLength(500);
    }

    private static void ConfigureZaloPayPayments(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ZaloPayPayment>();
        entity.ToTable("ZaloPayPayments", table => table.HasCheckConstraint("CK_ZaloPayPayments_State",
            "\"State\" IN ('pending', 'paid', 'expired', 'review')"));
        entity.HasKey(payment => payment.OrderId);
        entity.HasOne(payment => payment.Order).WithOne(order => order.ZaloPayPayment)
            .HasForeignKey<ZaloPayPayment>(payment => payment.OrderId);
        entity.HasIndex(payment => payment.AppTransactionId).IsUnique();
        entity.HasIndex(payment => payment.ProviderTransactionId).IsUnique();
        entity.HasIndex(payment => new { payment.State, payment.NextQueryAt });
        entity.Property(payment => payment.AppTransactionId).HasColumnType("varchar(40)").IsRequired();
        entity.Property(payment => payment.State).HasColumnType("varchar(12)").IsRequired();
        entity.Property(payment => payment.QrCode).HasMaxLength(1024);
        entity.Property(payment => payment.OrderUrl).HasMaxLength(1024);
    }

    private static void ConfigureOrderItems(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OrderItem>();
        entity.ToTable("OrderItems", table =>
        {
            table.HasCheckConstraint("CK_OrderItems_UnitPrice_NonNegative", "\"UnitPrice\" >= 0");
            table.HasCheckConstraint("CK_OrderItems_Quantity_Positive", "\"Quantity\" > 0");
            table.HasCheckConstraint("CK_OrderItems_LineTotal_Matches", "\"LineTotal\" = \"UnitPrice\" * \"Quantity\"");
        });
        entity.HasKey(x => x.OrderItemId);
        entity.HasIndex(x => new { x.VariantId, x.OrderId });
        entity.Property(x => x.ProductNameSnapshot).HasMaxLength(150).IsRequired();
        entity.Property(x => x.ProductSKUSnapshot).HasMaxLength(50).IsRequired();
        entity.Property(x => x.VariantNameSnapshot).HasMaxLength(100).IsRequired();
        entity.Property(x => x.UnitPrice).HasPrecision(18, 0);
        entity.Property(x => x.LineTotal).HasPrecision(18, 0);
        entity.HasOne(x => x.Order).WithMany(x => x.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        entity.HasOne(x => x.Variant).WithMany(x => x.OrderItems).HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureStatusHistories(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OrderStatusHistory>();
        entity.ToTable("OrderStatusHistories", table =>
            table.HasCheckConstraint("CK_OrderStatusHistories_NewStatus", "\"NewStatus\" IN ('pending', 'processing', 'shipping', 'completed', 'cancelled')"));
        entity.HasKey(x => x.HistoryId);
        entity.HasIndex(x => new { x.OrderId, x.ChangedAt });
        entity.Property(x => x.OldStatus).HasColumnType("varchar(16)").HasMaxLength(16);
        entity.Property(x => x.NewStatus).HasColumnType("varchar(16)").HasMaxLength(16).IsRequired();
        entity.Property(x => x.ChangedAt);
        entity.Property(x => x.Note).HasMaxLength(500);
        entity.HasOne(x => x.Order).WithMany(x => x.StatusHistories).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
    }


    private static void ConfigureCustomerProfiles(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<CustomerProfile>();
        entity.ToTable("CustomerProfiles");
        entity.HasKey(profile => profile.UserId);
        entity.Property(profile => profile.UserId).HasMaxLength(450);
        entity.Property(profile => profile.FullName).HasMaxLength(100).IsRequired();
        entity.Property(profile => profile.Phone).HasMaxLength(24);
        entity.Property(profile => profile.PhoneNormalized).HasMaxLength(20);
        entity.HasIndex(profile => profile.PhoneNormalized)
            .IsUnique().HasFilter("\"PhoneNormalized\" IS NOT NULL");
        entity.Property(profile => profile.ShippingAddress).HasMaxLength(300);
        entity.Property(profile => profile.UpdatedAt);
        entity.HasOne<CustomerUser>().WithOne().HasForeignKey<CustomerProfile>(profile => profile.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }

}
