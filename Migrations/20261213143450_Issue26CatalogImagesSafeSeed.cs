using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class Issue26CatalogImagesSafeSeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                SET XACT_ABORT ON;

                DECLARE @Products TABLE (
                    SKU nvarchar(50), Name nvarchar(150), Description nvarchar(max),
                    TopNotes nvarchar(200), HeartNotes nvarchar(200), BaseNotes nvarchar(200),
                    ScentGroupId int, CoverImage nvarchar(512));
                INSERT INTO @Products VALUES
                (N'CANDLE-COF-005', N'Saigon Morning Espresso', N'Tái hiện không khí quán cà phê sáng yên tĩnh với hạt Arabica rang mộc, cacao đắng nhẹ và kem sữa.', N'Hạt cà phê Arabica rang', N'Cacao nguyên chất, Hạt phỉ', N'Vani đen, Caramel cháy nhẹ', 5, N'/images/products/defaults/CANDLE-COF-005-150G.webp'),
                (N'CANDLE-SAN-006', N'Zen Sandalwood & Cedar', N'Chiều sâu tĩnh tại của đàn hương Ấn Độ và tuyết tùng, thích hợp khi đọc sách, tập yoga hoặc thiền định.', N'Bạch đậu khấu, Nhục đậu khấu', N'Gỗ đàn hương, Tuyết tùng', N'Hổ phách, Rêu sồi', 5, N'/images/products/defaults/CANDLE-SAN-006-200G-WOOD.webp'),
                (N'CANDLE-BLD-007', N'White Peach & Oolong Tea', N'Đào trắng giòn ngọt quyện cùng vị chát thanh khiết của trà Ô Long cao sơn, đem lại không gian trong trẻo.', N'Đào trắng, Cam ngọt', N'Trà Ô Long, Hoa nhài', N'Xạ hương trắng', 4, N'/images/products/defaults/CANDLE-BLD-007-160G.webp'),
                (N'CANDLE-BLD-008', N'Rainy Forest & Lemongrass', N'Sả chanh Việt Nam kết hợp hương thông xanh và đất ẩm sau mưa, giúp thanh lọc không khí và khử mùi phòng.', N'Sả chanh, Lá khuynh diệp', N'Lá thông, Hương thảo', N'Cỏ hương bài, Rêu xanh', 1, N'/images/products/defaults/CANDLE-BLD-008-100G-TIN.webp'),
                (N'CANDLE-BLD-009', N'Cozy Fireside & Tonka', N'Gỗ thông tuyết trầm ấm hòa cùng vị ngọt kem mịn của đậu Tonka trong hũ xi măng trắng vân mây thủ công.', N'Quế thanh, Tiêu đen', N'Gỗ thông, Khói gỗ nhẹ', N'Đậu Tonka, Vani, Hổ phách', 2, N'/images/products/defaults/CANDLE-BLD-009-220G-TERRAZZO.webp');

                INSERT INTO Products (CategoryId, ScentGroupId, SKU, Name, Description, TopNotes, HeartNotes, BaseNotes, ImagePath, IsActive, CreatedAt)
                SELECT 1, p.ScentGroupId, p.SKU, p.Name, p.Description, p.TopNotes, p.HeartNotes, p.BaseNotes, p.CoverImage, 1, SYSUTCDATETIME()
                FROM @Products p WHERE NOT EXISTS (SELECT 1 FROM Products x WHERE x.SKU = p.SKU);

                UPDATE x SET Name=p.Name, Description=p.Description, TopNotes=p.TopNotes, HeartNotes=p.HeartNotes, BaseNotes=p.BaseNotes,
                    ScentGroupId=p.ScentGroupId, CategoryId=1,
                    ImagePath=CASE WHEN x.ImagePath IS NULL OR x.ImagePath LIKE N'/images/lumi/%' OR x.ImagePath = N'/images/products/defaults/' + p.SKU + N'.png' THEN p.CoverImage ELSE x.ImagePath END
                FROM Products x JOIN @Products p ON p.SKU=x.SKU;

                DECLARE @Variants TABLE (SKU nvarchar(50), Name nvarchar(100), ImagePath nvarchar(512), Price decimal(18,0), Stock int, IsCover bit);
                INSERT INTO @Variants VALUES
                (N'CANDLE-COF-005',N'150g - Hũ thủy tinh nâu',N'/images/products/defaults/CANDLE-COF-005-150G.webp',189000,20,1),
                (N'CANDLE-COF-005',N'250g - Hũ thủy tinh nâu',N'/images/products/defaults/CANDLE-COF-005-250G.webp',269000,12,0),
                (N'CANDLE-SAN-006',N'200g - Bấc gỗ',N'/images/products/defaults/CANDLE-SAN-006-200G-WOOD.webp',239000,20,1),
                (N'CANDLE-SAN-006',N'300g - Bấc gỗ',N'/images/products/defaults/CANDLE-SAN-006-300G-WOOD.webp',329000,12,0),
                (N'CANDLE-BLD-007',N'160g - Hũ mờ pastel',N'/images/products/defaults/CANDLE-BLD-007-160G.webp',195000,20,1),
                (N'CANDLE-BLD-007',N'260g - Hũ mờ pastel',N'/images/products/defaults/CANDLE-BLD-007-260G.webp',275000,12,0),
                (N'CANDLE-BLD-008',N'100g - Hũ thiếc du lịch',N'/images/products/defaults/CANDLE-BLD-008-100G-TIN.webp',119000,20,1),
                (N'CANDLE-BLD-008',N'200g - Hũ thủy tinh',N'/images/products/defaults/CANDLE-BLD-008-200G-GLASS.webp',189000,12,0),
                (N'CANDLE-BLD-009',N'220g - Hũ Terrazzo',N'/images/products/defaults/CANDLE-BLD-009-220G-TERRAZZO.webp',249000,20,1),
                (N'CANDLE-BLD-009',N'320g - Hũ Terrazzo',N'/images/products/defaults/CANDLE-BLD-009-320G-TERRAZZO.webp',339000,12,0),
                (N'CANDLE-LAV-001',N'150g - Bấc cotton',N'/images/products/defaults/CANDLE-LAV-001-150G-COTTON.webp',189000,20,1),
                (N'CANDLE-LAV-001',N'150g - Bấc gỗ',N'/images/products/defaults/CANDLE-LAV-001-150G-WOOD.webp',209000,15,0),
                (N'CANDLE-VAN-002',N'150g - Hũ trắng sữa',N'/images/products/defaults/CANDLE-VAN-002-150G-MILK.webp',179000,20,1),
                (N'CANDLE-VAN-002',N'250g - Hũ trắng sữa',N'/images/products/defaults/CANDLE-VAN-002-250G-MILK.webp',259000,12,0);

                INSERT INTO ProductVariants (ProductId, Name, ImagePath, IsCover, Price, Stock, IsActive, CreatedAt)
                SELECT p.ProductId, v.Name, v.ImagePath, v.IsCover, v.Price, v.Stock, 1, SYSUTCDATETIME()
                FROM @Variants v JOIN Products p ON p.SKU=v.SKU
                WHERE NOT EXISTS (SELECT 1 FROM ProductVariants x WHERE x.ProductId=p.ProductId AND x.Name=v.Name);

                UPDATE x SET ImagePath=v.ImagePath, IsCover=v.IsCover
                FROM ProductVariants x JOIN Products p ON p.ProductId=x.ProductId
                JOIN @Variants v ON v.SKU=p.SKU AND v.Name=x.Name
                WHERE x.ImagePath IS NULL OR x.ImagePath = N'/images/products/defaults/' + v.SKU + N'.png'
                   OR x.ImagePath LIKE N'/images/lumi/%';

                UPDATE p SET ImagePath=v.ImagePath
                FROM Products p JOIN @Variants v ON v.SKU=p.SKU AND v.IsCover=1
                WHERE p.ImagePath IS NULL OR p.ImagePath = N'/images/products/defaults/' + p.SKU + N'.png'
                   OR p.ImagePath LIKE N'/images/lumi/%';
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally retain catalog rows: orders or Admin edits may now depend on them.

        }
    }
}
