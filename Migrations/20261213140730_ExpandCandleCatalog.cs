using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class ExpandCandleCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DECLARE @images nvarchar(50) = N'/images/products/defaults/';
                DECLARE @catalog TABLE (
                    SKU nvarchar(50) PRIMARY KEY, Name nvarchar(150), ScentGroup nvarchar(100),
                    Description nvarchar(500), TopNotes nvarchar(200), HeartNotes nvarchar(200), BaseNotes nvarchar(200),
                    SmallName nvarchar(100), SmallPrice int, LargeName nvarchar(100), LargePrice int, LargePhoto nvarchar(50)
                );
                INSERT INTO @catalog VALUES
                    (N'CANDLE-COF-005', N'Saigon Morning Espresso', N'Ngọt ngào & ấm áp',
                     N'Hương cà phê Arabica rang mộc quyện với cacao đắng nhẹ và kem sữa, gợi một buổi sáng ở quán cà phê Sài Gòn.',
                     N'Cà phê Arabica rang', N'Cacao, hạt phỉ', N'Vani đen, caramel cháy nhẹ',
                     N'150g - Hũ thủy tinh nâu', 189000, N'250g - Hũ thủy tinh nâu', 269000, N'CANDLE-COF-005-250g.webp'),
                    (N'CANDLE-SAN-006', N'Zen Sandalwood & Cedar', N'Hương gỗ',
                     N'Gỗ đàn hương và tuyết tùng ấm, điểm chút bạch đậu khấu. Bấc gỗ trong hũ màu than hợp với góc đọc sách yên tĩnh.',
                     N'Bạch đậu khấu, nhục đậu khấu', N'Gỗ đàn hương, tuyết tùng', N'Hổ phách, rêu sồi',
                     N'200g - Bấc gỗ', 239000, N'300g - Bấc gỗ', 329000, N'CANDLE-SAN-006-300g.webp'),
                    (N'CANDLE-BLD-007', N'White Peach & Oolong Tea', N'Tươi mát & năng lượng',
                     N'Đào trắng và cam ngọt mở đầu, nhường chỗ cho trà ô long thoảng vị chát và hương nhài dịu nhẹ.',
                     N'Đào trắng, cam ngọt', N'Trà ô long, hoa nhài', N'Xạ hương trắng',
                     N'160g - Hũ mờ pastel', 195000, N'260g - Hũ mờ pastel', 275000, N'CANDLE-BLD-007-260g.webp'),
                    (N'CANDLE-BLD-008', N'Rainy Forest & Lemongrass', N'Thảo mộc & thư giãn',
                     N'Sả chanh tươi và khuynh diệp hòa cùng lá thông, hương thảo và mùi rêu ẩm sau cơn mưa.',
                     N'Sả chanh, khuynh diệp', N'Lá thông, hương thảo', N'Cỏ hương bài, rêu xanh',
                     N'100g - Hũ thiếc du lịch', 119000, N'200g - Hũ thủy tinh', 189000, N'CANDLE-BLD-008-200g.webp'),
                    (N'CANDLE-BLD-009', N'Cozy Fireside & Tonka', N'Ngọt ngào & ấm áp',
                     N'Trong hũ terrazzo màu kem, hương quế và khói gỗ thông dịu dần, để lại vị ngọt ấm của đậu Tonka và vani.',
                     N'Quế thanh, tiêu đen', N'Gỗ thông, khói gỗ nhẹ', N'Đậu Tonka, vani, hổ phách',
                     N'220g - Hũ Terrazzo', 249000, N'320g - Hũ Terrazzo', 339000, N'CANDLE-BLD-009-320g.webp');

                -- Leave existing products (including inactive SKUs) and all their variants alone.
                DELETE c FROM @catalog c JOIN Products p ON p.SKU = c.SKU;
                DECLARE @created TABLE (ProductId int PRIMARY KEY, SKU nvarchar(50));
                INSERT INTO Products (SKU, Name, CategoryId, ScentGroupId, Description, TopNotes, HeartNotes, BaseNotes, ImagePath)
                OUTPUT inserted.ProductId, inserted.SKU INTO @created
                SELECT c.SKU, c.Name, category.CategoryId, scent.ScentGroupId, c.Description,
                       c.TopNotes, c.HeartNotes, c.BaseNotes, @images + c.SKU + N'.png'
                FROM @catalog c
                JOIN Categories category ON category.Name = N'Nến thơm' AND category.IsActive = 1
                JOIN ScentGroups scent ON scent.Name = c.ScentGroup AND scent.IsActive = 1;

                IF (SELECT COUNT(*) FROM @created) <> (SELECT COUNT(*) FROM @catalog)
                    THROW 51026, N'Kiểm tra danh mục Nến thơm và các nhóm hương đang bán trước khi cập nhật bộ nến mẫu.', 1;

                INSERT INTO ProductVariants (ProductId, Name, Price, Stock, ImagePath, IsCover)
                SELECT p.ProductId, v.Name, v.Price, v.Stock, @images + v.Photo, v.IsCover
                FROM @created p JOIN @catalog c ON c.SKU = p.SKU
                CROSS APPLY (VALUES
                    (c.SmallName, c.SmallPrice, 12, c.SKU + N'.png', 1),
                    (c.LargeName, c.LargePrice, 8, c.LargePhoto, 0)
                ) v(Name, Price, Stock, Photo, IsCover);

                -- Only replace the original shared PNG on the matching seeded variants.
                DECLARE @changed TABLE (ProductId int, ImagePath nvarchar(512), IsCover bit);
                UPDATE v SET ImagePath = @images + p.SKU + photo.Suffix
                OUTPUT inserted.ProductId, inserted.ImagePath, inserted.IsCover INTO @changed
                FROM ProductVariants v JOIN Products p ON p.ProductId = v.ProductId
                JOIN (VALUES
                    (N'CANDLE-LAV-001', N'150g - Bấc cotton', N'-150g-cotton.webp'),
                    (N'CANDLE-LAV-001', N'150g - Bấc gỗ', N'-150g-wood.webp'),
                    (N'CANDLE-VAN-002', N'250g - Hũ trắng sữa', N'-250g.webp')
                ) photo(SKU, Name, Suffix) ON p.SKU = photo.SKU AND v.Name = photo.Name
                WHERE v.ImagePath = @images + p.SKU + N'.png';

                UPDATE p SET ImagePath = c.ImagePath
                FROM Products p JOIN @changed c ON p.ProductId = c.ProductId AND c.IsCover = 1
                WHERE p.ImagePath = @images + p.SKU + N'.png';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Catalog entries may now have edits or order references. A downgrade keeps them.
        }
    }
}
