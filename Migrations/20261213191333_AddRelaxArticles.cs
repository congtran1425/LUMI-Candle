using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class AddRelaxArticles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RelaxArticles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Slug = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Category = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Excerpt = table.Column<string>(type: "nvarchar(350)", maxLength: 350, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CoverPath = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    ReadMinutes = table.Column<int>(type: "int", nullable: false),
                    IsFeatured = table.Column<bool>(type: "bit", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RelaxArticles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RelaxArticles_PublishedAt",
                table: "RelaxArticles",
                column: "PublishedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RelaxArticles_Slug",
                table: "RelaxArticles",
                column: "Slug",
                unique: true);

            var publishedAt = new DateTimeOffset(2026, 12, 13, 18, 47, 5, TimeSpan.Zero);
            migrationBuilder.InsertData(
                table: "RelaxArticles",
                columns: new[]
                {
                    "Slug", "Title", "Category", "Excerpt", "Body", "CoverPath",
                    "ReadMinutes", "IsFeatured", "PublishedAt", "UpdatedAt"
                },
                values: new object[,]
                {
                    {
                        "mot-khoang-nghi-sau-gio-lam",
                        "Một khoảng nghỉ sau giờ làm",
                        "Chăm sóc tinh thần",
                        "Khép lại một ngày dài bằng một khoảng lặng nhỏ, nơi bạn không cần vội vàng làm thêm điều gì.",
                        """
                        Khi tan làm, đôi khi cơ thể đã rời khỏi bàn làm việc nhưng tâm trí vẫn mắc lại trong danh sách những việc chưa xong. Hãy dành vài phút để chuyển nhịp: đặt điện thoại xuống, mở cửa sổ và thắp một ngọn nến ở nơi an toàn.

                        Ngồi thoải mái, thả lỏng vai rồi hít vào chậm rãi. Khi thở ra, thử để những suy nghĩ về công việc lùi lại phía sau. Bạn không cần làm cho đầu óc trống rỗng; chỉ cần nhận ra mình đang ở đây, trong căn phòng quen thuộc, và ngày làm việc đã khép lại.

                        Một khoảng nghỉ ngắn như vậy có thể trở thành dấu mốc dịu dàng giữa công việc và buổi tối riêng của bạn. Chọn mùi hương nhẹ, ánh sáng vừa đủ và để bản thân nghỉ ngơi theo cách phù hợp nhất.
                        """,
                        "~/images/lumi/about/candle.jpg", 4, true, publishedAt, publishedAt
                    },
                    {
                        "chon-mui-huong-cho-goc-doc-sach",
                        "Chọn mùi hương cho góc đọc sách",
                        "Mẹo dùng nến",
                        "Một hương thơm dịu nhẹ và ánh sáng ấm có thể giúp góc đọc sách trở nên dễ chịu hơn.",
                        """
                        Bắt đầu bằng diện tích căn phòng và thời lượng bạn thường đọc. Với góc nhỏ, hãy chọn mùi thoảng nhẹ để hương không lấn át trang sách. Oải hương, gỗ đàn hương hoặc một chút hương trà thường hợp với những buổi đọc chậm.

                        Đặt nến trên bề mặt phẳng, cách sách, rèm và giấy một khoảng an toàn. Trước khi thắp, cắt bấc còn khoảng 5 mm; lần đốt đầu tiên nên đủ lâu để bề mặt sáp tan đều đến gần thành hũ.

                        Nếu bạn nhạy cảm với hương thơm, hãy thử đốt trong thời gian ngắn và mở cửa thông thoáng. Góc đọc sách dễ chịu nhất vẫn là nơi bạn thấy thoải mái và an toàn.
                        """,
                        "~/images/products/defaults/CANDLE-LAV-001.png", 3, false, publishedAt, publishedAt
                    },
                    {
                        "mot-buoi-toi-cham-lai",
                        "Một buổi tối chậm lại",
                        "Câu chuyện Lumi",
                        "Một tách trà, vài trang sách và ánh nến ấm — đôi khi một buổi tối trọn vẹn chỉ cần những điều giản dị.",
                        """
                        Lumi hình dung một buổi tối bình yên bắt đầu khi bạn cho phép mình làm mọi việc chậm hơn một chút. Pha một tách trà, chọn cuốn sách đang đọc dở và tắt bớt những nguồn sáng không cần thiết.

                        Thắp nến ở vị trí vững chắc, tránh luồng gió và luôn ở gần để trông chừng. Khi đã tìm được tư thế thoải mái, hãy đọc vài trang mà không đặt mục tiêu phải đọc thật nhanh hay thật nhiều.

                        Những nghi thức nhỏ không cần hoàn hảo. Chúng chỉ nhắc ta dành một phần buổi tối cho chính mình, để ngày mới bắt đầu bằng một tâm trí nhẹ nhàng hơn.
                        """,
                        "~/images/lumi/relax/evening-reading.webp", 3, false, publishedAt, publishedAt
                    }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RelaxArticles");
        }
    }
}
