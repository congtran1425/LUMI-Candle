using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogVariantAttributes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "WeightGrams",
                table: "ProductVariants",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WickType",
                table: "ProductVariants",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            // Use the current catalog names so Admin edits to seeded variants are respected.
            // Execute after the migration has added the columns, including in the idempotent release script.
            const string backfill = """
                -- Derive only attributes that can be read from the current catalog.
                UPDATE v
                SET WeightGrams = CASE WHEN parsed.Weight BETWEEN 1 AND 5000 THEN parsed.Weight ELSE NULL END,
                    WickType = CASE
                        WHEN n.Name COLLATE Latin1_General_100_CI_AI LIKE N'%Bấc gỗ%' THEN N'wood'
                        WHEN n.Name COLLATE Latin1_General_100_CI_AI LIKE N'%Bấc cotton%' THEN N'cotton'
                        WHEN parsed.Weight BETWEEN 1 AND 5000
                            AND (p.CategoryId = 1 OR n.Name COLLATE Latin1_General_100_CI_AI LIKE N'%Hũ%') THEN N'cotton'
                        ELSE NULL END
                FROM ProductVariants AS v
                JOIN Products AS p ON p.ProductId = v.ProductId
                CROSS APPLY (VALUES (LTRIM(v.Name))) AS n(Name)
                CROSS APPLY (VALUES (PATINDEX(N'%[^0-9]%', n.Name + N'!'))) AS pos(FirstNonDigit)
                CROSS APPLY (VALUES (CASE
                    WHEN pos.FirstNonDigit > 1 AND SUBSTRING(n.Name, pos.FirstNonDigit, 1) COLLATE Latin1_General_100_CI_AI = N'g'
                    THEN TRY_CONVERT(int, LEFT(n.Name, pos.FirstNonDigit - 1))
                    ELSE NULL END)) AS parsed(Weight)
                WHERE p.CategoryId <> 2;
                """;
            migrationBuilder.Sql($"EXEC(N'{backfill.Replace("'", "''")}');");

            migrationBuilder.CreateIndex(
                name: "IX_ProductVariants_ProductId_IsActive",
                table: "ProductVariants",
                columns: new[] { "ProductId", "IsActive" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductVariants_WeightGrams",
                table: "ProductVariants",
                sql: "[WeightGrams] IS NULL OR [WeightGrams] BETWEEN 1 AND 5000");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductVariants_WickType",
                table: "ProductVariants",
                sql: "[WickType] IS NULL OR [WickType] COLLATE Latin1_General_100_BIN2 IN (N'cotton', N'wood')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductVariants_ProductId_IsActive",
                table: "ProductVariants");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductVariants_WeightGrams",
                table: "ProductVariants");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductVariants_WickType",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "WeightGrams",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "WickType",
                table: "ProductVariants");
        }
    }
}
