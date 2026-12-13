using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<CustomerUser>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ScentGroup> ScentGroups => Set<ScentGroup>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderStatusHistory> OrderStatusHistories => Set<OrderStatusHistory>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();
    public DbSet<NewsletterSubscription> NewsletterSubscriptions => Set<NewsletterSubscription>();
    public DbSet<CustomerProfile> CustomerProfiles => Set<CustomerProfile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        ConfigureCustomerIdentity(modelBuilder);
        ConfigureCategories(modelBuilder);
        ConfigureScentGroups(modelBuilder);
        ConfigureProducts(modelBuilder);
        ConfigureVariants(modelBuilder);
        ConfigureOrders(modelBuilder);
        ConfigureOrderItems(modelBuilder);
        ConfigureStatusHistories(modelBuilder);
        ConfigureCustomerCommunications(modelBuilder);
        ConfigureCustomerProfiles(modelBuilder);
        SeedCatalog(modelBuilder);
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
        subscriptions.Property(x => x.EmailKey).HasMaxLength(254).UseCollation("Latin1_General_100_BIN2");
        subscriptions.Property(x => x.Email).HasMaxLength(254);
        subscriptions.HasIndex(x => x.RegisteredAt);
    }

    private static void ConfigureCustomerIdentity(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CustomerUser>(entity =>
        {
            entity.Property(user => user.DisplayName).HasMaxLength(100).IsRequired();
            entity.HasIndex(user => user.NormalizedEmail).IsUnique()
                .HasDatabaseName("EmailIndex");
        });
    }

    private static void ConfigureCategories(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Category>();
        entity.ToTable("Categories");
        entity.HasKey(x => x.CategoryId);
        entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
        entity.HasIndex(x => x.Name).IsUnique();
        entity.Property(x => x.Description).HasMaxLength(500);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
    }

    private static void ConfigureScentGroups(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ScentGroup>();
        entity.ToTable("ScentGroups");
        entity.HasKey(x => x.ScentGroupId);
        entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
        entity.HasIndex(x => x.Name).IsUnique();
        entity.Property(x => x.Description).HasMaxLength(500);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
    }

    private static void ConfigureProducts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Product>();
        entity.ToTable("Products");
        entity.HasKey(x => x.ProductId);
        entity.Property(x => x.SKU).HasMaxLength(50).IsRequired();
        entity.HasIndex(x => x.SKU).IsUnique();
        entity.Property(x => x.Name).HasMaxLength(150).IsRequired();
        entity.Property(x => x.Description).HasColumnType("nvarchar(max)");
        entity.Property(x => x.TopNotes).HasMaxLength(200);
        entity.Property(x => x.HeartNotes).HasMaxLength(200);
        entity.Property(x => x.BaseNotes).HasMaxLength(200);
        entity.Property(x => x.ImagePath).HasMaxLength(512);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
        entity.Property(x => x.UpdatedAt).IsConcurrencyToken();
        entity.HasOne(x => x.Category).WithMany(x => x.Products).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(x => x.ScentGroup).WithMany(x => x.Products).HasForeignKey(x => x.ScentGroupId).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureVariants(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ProductVariant>();
        entity.ToTable("ProductVariants", table =>
        {
            table.HasCheckConstraint("CK_ProductVariants_Price_NonNegative", "[Price] >= 0");
            table.HasCheckConstraint("CK_ProductVariants_Stock_NonNegative", "[Stock] >= 0");
        });
        entity.HasKey(x => x.VariantId);
        entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
        entity.Property(x => x.ImagePath).HasMaxLength(512);
        entity.HasIndex(x => new { x.ProductId, x.Name }).IsUnique();
        entity.Property(x => x.Price).HasPrecision(18, 0);
        entity.Property(x => x.IsActive).HasDefaultValue(true);
        entity.Property(x => x.CreatedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");
        entity.Property(x => x.UpdatedAt).HasColumnType("datetime2");
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasOne(x => x.Product).WithMany(x => x.Variants).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureOrders(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<Order>();
        entity.ToTable("Orders", table =>
        {
            table.HasCheckConstraint("CK_Orders_PaymentMethod_COD", "[PaymentMethod] = 'COD'");
            table.HasCheckConstraint("CK_Orders_Status", "[Status] IN ('pending', 'processing', 'shipping', 'completed', 'cancelled')");
            table.HasCheckConstraint("CK_Orders_Subtotal_NonNegative", "[Subtotal] >= 0");
            table.HasCheckConstraint("CK_Orders_FeeAndTotal_Together", "([ShippingFee] IS NULL AND [TotalAmount] IS NULL) OR ([ShippingFee] IS NOT NULL AND [TotalAmount] IS NOT NULL)");
            table.HasCheckConstraint("CK_Orders_TotalAmount_Matches", "[TotalAmount] IS NULL OR ([ShippingFee] >= 0 AND [TotalAmount] = [Subtotal] + [ShippingFee])");
        });
        entity.HasKey(x => x.OrderId);
        entity.Property(x => x.OrderCode).HasMaxLength(50).IsRequired();
        entity.HasIndex(x => x.OrderCode).IsUnique();
        entity.HasIndex(x => x.CheckoutRequestId).IsUnique();
        entity.HasIndex(x => new { x.Status, x.OrderDate });
        entity.Property(x => x.CheckoutRequestId).IsRequired();
        entity.Property(x => x.RecipientName).HasMaxLength(150).IsRequired();
        entity.Property(x => x.Phone).HasMaxLength(20).IsRequired();
        entity.Property(x => x.ShippingAddress).HasMaxLength(500).IsRequired();
        entity.Property(x => x.OrderDate).HasColumnType("datetime2");
        entity.Property(x => x.PaymentMethod).HasColumnType("varchar(10)").HasMaxLength(10).HasDefaultValue("COD");
        entity.Property(x => x.Status).HasColumnType("varchar(16)").HasMaxLength(16).HasDefaultValue(OrderStatuses.Pending);
        entity.Property(x => x.Subtotal).HasPrecision(18, 0);
        entity.Property(x => x.ShippingFee).HasPrecision(18, 0);
        entity.Property(x => x.TotalAmount).HasPrecision(18, 0);
        entity.Property(x => x.Note).HasMaxLength(500);
    }

    private static void ConfigureOrderItems(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<OrderItem>();
        entity.ToTable("OrderItems", table =>
        {
            table.HasCheckConstraint("CK_OrderItems_UnitPrice_NonNegative", "[UnitPrice] >= 0");
            table.HasCheckConstraint("CK_OrderItems_Quantity_Positive", "[Quantity] > 0");
            table.HasCheckConstraint("CK_OrderItems_LineTotal_Matches", "[LineTotal] = [UnitPrice] * [Quantity]");
        });
        entity.HasKey(x => x.OrderItemId);
        entity.HasIndex(x => new { x.OrderId, x.VariantId }).IsUnique();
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
            table.HasCheckConstraint("CK_OrderStatusHistories_NewStatus", "[NewStatus] IN ('pending', 'processing', 'shipping', 'completed', 'cancelled')"));
        entity.HasKey(x => x.HistoryId);
        entity.HasIndex(x => new { x.OrderId, x.ChangedAt });
        entity.Property(x => x.OldStatus).HasColumnType("varchar(16)").HasMaxLength(16);
        entity.Property(x => x.NewStatus).HasColumnType("varchar(16)").HasMaxLength(16).IsRequired();
        entity.Property(x => x.ChangedAt).HasColumnType("datetime2");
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
        entity.Property(profile => profile.ShippingAddress).HasMaxLength(300);
        entity.Property(profile => profile.UpdatedAt).HasColumnType("datetime2");
        entity.HasOne<CustomerUser>().WithOne().HasForeignKey<CustomerProfile>(profile => profile.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void SeedCatalog(ModelBuilder modelBuilder)
    {
        var timestamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        modelBuilder.Entity<Category>().HasData(
            new Category { CategoryId = 1, Name = "Nến thơm", Description = "Nến thơm LUMI Candle", IsActive = true, CreatedAt = timestamp },
            new Category { CategoryId = 2, Name = "Bộ quà tặng", Description = "Bộ sản phẩm quà tặng", IsActive = true, CreatedAt = timestamp });
        modelBuilder.Entity<ScentGroup>().HasData(
            new ScentGroup { ScentGroupId = 1, Name = "Thảo mộc & thư giãn", IsActive = true, CreatedAt = timestamp },
            new ScentGroup { ScentGroupId = 2, Name = "Ngọt ngào & ấm áp", IsActive = true, CreatedAt = timestamp },
            new ScentGroup { ScentGroupId = 3, Name = "Hương hoa", IsActive = true, CreatedAt = timestamp },
            new ScentGroup { ScentGroupId = 4, Name = "Tươi mát & năng lượng", IsActive = true, CreatedAt = timestamp },
            new ScentGroup { ScentGroupId = 5, Name = "Hương gỗ", IsActive = true, CreatedAt = timestamp });
        modelBuilder.Entity<Product>().HasData(
            new Product { ProductId = 1, CategoryId = 1, ScentGroupId = 1, SKU = "CANDLE-LAV-001", Name = "Midnight Lavender", Description = "Nến thơm hoa oải hương", TopNotes = "Cam Bergamot", HeartNotes = "Oải hương, cúc La Mã", BaseNotes = "Xạ hương trắng", ImagePath = "/images/products/defaults/CANDLE-LAV-001-150G-COTTON.webp", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 2, CategoryId = 1, ScentGroupId = 2, SKU = "CANDLE-VAN-002", Name = "Warm Vanilla Bean", Description = "Nến thơm vani ấm áp", TopNotes = "Hạnh nhân", HeartNotes = "Vani Madagascar", BaseNotes = "Đậu Tonka", ImagePath = "/images/products/defaults/CANDLE-VAN-002-150G-MILK.webp", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 3, CategoryId = 1, ScentGroupId = 3, SKU = "CANDLE-ROS-003", Name = "Velvet Damask Rose", Description = "Nến thơm hoa hồng Damask", TopNotes = "Quả vải", HeartNotes = "Hoa hồng Damask", BaseNotes = "Gỗ tuyết tùng", ImagePath = "/images/products/defaults/CANDLE-ROS-003.png", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 4, CategoryId = 1, ScentGroupId = 4, SKU = "CANDLE-CIT-004", Name = "Sunny Yuzu & Bergamot", Description = "Nến thơm thanh mát từ yuzu", TopNotes = "Yuzu, chanh vàng", HeartNotes = "Cam Bergamot", BaseNotes = "Trà xanh", ImagePath = "/images/products/defaults/CANDLE-CIT-004.png", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 5, CategoryId = 2, ScentGroupId = 5, SKU = "CANDLE-GFT-010", Name = "Discovery Mini Gift Set", Description = "Bộ quà tặng bốn mùi hương", TopNotes = "Hỗn hợp hương", HeartNotes = "Sáp đậu nành", BaseNotes = "Hương thơm dịu nhẹ", ImagePath = "/images/products/defaults/CANDLE-GFT-010.png", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 6, CategoryId = 1, ScentGroupId = 5, SKU = "CANDLE-COF-005", Name = "Saigon Morning Espresso", Description = "Tái hiện không khí quán cà phê sáng yên tĩnh với hạt Arabica rang mộc, cacao đắng nhẹ và kem sữa.", TopNotes = "Hạt cà phê Arabica rang", HeartNotes = "Cacao nguyên chất, Hạt phỉ", BaseNotes = "Vani đen, Caramel cháy nhẹ", ImagePath = "/images/products/defaults/CANDLE-COF-005-150G.webp", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 7, CategoryId = 1, ScentGroupId = 5, SKU = "CANDLE-SAN-006", Name = "Zen Sandalwood & Cedar", Description = "Chiều sâu tĩnh tại của đàn hương Ấn Độ và tuyết tùng, thích hợp khi đọc sách, tập yoga hoặc thiền định.", TopNotes = "Bạch đậu khấu, Nhục đậu khấu", HeartNotes = "Gỗ đàn hương, Tuyết tùng", BaseNotes = "Hổ phách, Rêu sồi", ImagePath = "/images/products/defaults/CANDLE-SAN-006-200G-WOOD.webp", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 8, CategoryId = 1, ScentGroupId = 4, SKU = "CANDLE-BLD-007", Name = "White Peach & Oolong Tea", Description = "Đào trắng giòn ngọt quyện cùng vị chát thanh khiết của trà Ô Long cao sơn, đem lại không gian trong trẻo.", TopNotes = "Đào trắng, Cam ngọt", HeartNotes = "Trà Ô Long, Hoa nhài", BaseNotes = "Xạ hương trắng", ImagePath = "/images/products/defaults/CANDLE-BLD-007-160G.webp", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 9, CategoryId = 1, ScentGroupId = 1, SKU = "CANDLE-BLD-008", Name = "Rainy Forest & Lemongrass", Description = "Sả chanh Việt Nam kết hợp hương thông xanh và đất ẩm sau mưa, giúp thanh lọc không khí và khử mùi phòng.", TopNotes = "Sả chanh, Lá khuynh diệp", HeartNotes = "Lá thông, Hương thảo", BaseNotes = "Cỏ hương bài, Rêu xanh", ImagePath = "/images/products/defaults/CANDLE-BLD-008-100G-TIN.webp", IsActive = true, CreatedAt = timestamp },
            new Product { ProductId = 10, CategoryId = 1, ScentGroupId = 2, SKU = "CANDLE-BLD-009", Name = "Cozy Fireside & Tonka", Description = "Gỗ thông tuyết trầm ấm hòa cùng vị ngọt kem mịn của đậu Tonka trong hũ xi măng trắng vân mây thủ công.", TopNotes = "Quế thanh, Tiêu đen", HeartNotes = "Gỗ thông, Khói gỗ nhẹ", BaseNotes = "Đậu Tonka, Vani, Hổ phách", ImagePath = "/images/products/defaults/CANDLE-BLD-009-220G-TERRAZZO.webp", IsActive = true, CreatedAt = timestamp });
        modelBuilder.Entity<ProductVariant>().HasData(
            new ProductVariant { VariantId = 1, ProductId = 1, ImagePath = "/images/products/defaults/CANDLE-LAV-001-150G-COTTON.webp", IsCover = true, Name = "150g - Bấc cotton", Price = 189000, Stock = 20, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 2, ProductId = 1, ImagePath = "/images/products/defaults/CANDLE-LAV-001-150G-WOOD.webp", IsCover = false, Name = "150g - Bấc gỗ", Price = 209000, Stock = 15, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 3, ProductId = 2, ImagePath = "/images/products/defaults/CANDLE-VAN-002-150G-MILK.webp", IsCover = true, Name = "150g - Hũ trắng sữa", Price = 179000, Stock = 20, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 4, ProductId = 2, ImagePath = "/images/products/defaults/CANDLE-VAN-002-250G-MILK.webp", IsCover = false, Name = "250g - Hũ trắng sữa", Price = 259000, Stock = 12, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 5, ProductId = 3, ImagePath = "/images/products/defaults/CANDLE-ROS-003.png", IsCover = true, Name = "180g - Hũ gốm", Price = 219000, Stock = 10, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 6, ProductId = 4, ImagePath = "/images/products/defaults/CANDLE-CIT-004.png", IsCover = true, Name = "150g - Bấc cotton", Price = 169000, Stock = 18, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 7, ProductId = 5, ImagePath = "/images/products/defaults/CANDLE-GFT-010.png", IsCover = true, Name = "Hộp quà cơ bản", Price = 399000, Stock = 8, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 8, ProductId = 6, ImagePath = "/images/products/defaults/CANDLE-COF-005-150G.webp", IsCover = true, Name = "150g - Hũ thủy tinh nâu", Price = 189000, Stock = 20, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 9, ProductId = 6, ImagePath = "/images/products/defaults/CANDLE-COF-005-250G.webp", IsCover = false, Name = "250g - Hũ thủy tinh nâu", Price = 269000, Stock = 12, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 10, ProductId = 7, ImagePath = "/images/products/defaults/CANDLE-SAN-006-200G-WOOD.webp", IsCover = true, Name = "200g - Bấc gỗ", Price = 239000, Stock = 20, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 11, ProductId = 7, ImagePath = "/images/products/defaults/CANDLE-SAN-006-300G-WOOD.webp", IsCover = false, Name = "300g - Bấc gỗ", Price = 329000, Stock = 12, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 12, ProductId = 8, ImagePath = "/images/products/defaults/CANDLE-BLD-007-160G.webp", IsCover = true, Name = "160g - Hũ mờ pastel", Price = 195000, Stock = 20, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 13, ProductId = 8, ImagePath = "/images/products/defaults/CANDLE-BLD-007-260G.webp", IsCover = false, Name = "260g - Hũ mờ pastel", Price = 275000, Stock = 12, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 14, ProductId = 9, ImagePath = "/images/products/defaults/CANDLE-BLD-008-100G-TIN.webp", IsCover = true, Name = "100g - Hũ thiếc du lịch", Price = 119000, Stock = 20, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 15, ProductId = 9, ImagePath = "/images/products/defaults/CANDLE-BLD-008-200G-GLASS.webp", IsCover = false, Name = "200g - Hũ thủy tinh", Price = 189000, Stock = 12, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 16, ProductId = 10, ImagePath = "/images/products/defaults/CANDLE-BLD-009-220G-TERRAZZO.webp", IsCover = true, Name = "220g - Hũ Terrazzo", Price = 249000, Stock = 20, IsActive = true, CreatedAt = timestamp },
            new ProductVariant { VariantId = 17, ProductId = 10, ImagePath = "/images/products/defaults/CANDLE-BLD-009-320G-TERRAZZO.webp", IsCover = false, Name = "320g - Hũ Terrazzo", Price = 339000, Stock = 12, IsActive = true, CreatedAt = timestamp });
    }
}
