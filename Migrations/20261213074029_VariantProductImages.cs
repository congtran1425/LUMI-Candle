using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class VariantProductImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ImagePath",
                table: "ProductVariants",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCover",
                table: "ProductVariants",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Preserve live images, including custom uploads, instead of overwriting seed IDs.
            // Defer compilation until both columns exist in the same idempotent SQL Server batch.
            migrationBuilder.Sql("""
                EXEC(N'
                WITH ranked AS (
                    SELECT v.VariantId, p.ImagePath,
                           ROW_NUMBER() OVER (PARTITION BY v.ProductId
                               ORDER BY v.IsActive DESC, v.Price, v.VariantId) AS position
                    FROM ProductVariants v JOIN Products p ON p.ProductId = v.ProductId
                    WHERE p.ImagePath IS NOT NULL
                )
                UPDATE v SET v.ImagePath = r.ImagePath,
                             v.IsCover = CASE WHEN r.position = 1 THEN 1 ELSE 0 END
                FROM ProductVariants v JOIN ranked r ON r.VariantId = v.VariantId;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ImagePath",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "IsCover",
                table: "ProductVariants");
        }
    }
}
