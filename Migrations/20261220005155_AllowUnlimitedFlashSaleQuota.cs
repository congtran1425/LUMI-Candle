using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class AllowUnlimitedFlashSaleQuota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Promotions_Scope",
                table: "Promotions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Promotions_Scope",
                table: "Promotions",
                sql: "([Scope] = 'selected' AND [AllProductsPercent] IS NULL AND [AllProductsQuantityLimit] IS NULL AND [AllProductsPerCustomerLimit] IS NULL) OR ([Scope] = 'all_products' AND [AllProductsPercent] IS NOT NULL AND [AllProductsPercent] BETWEEN 1 AND 90 AND ([AllProductsQuantityLimit] IS NULL OR ([Kind] = 'flash' AND [AllProductsQuantityLimit] >= 1)) AND ([AllProductsPerCustomerLimit] IS NULL OR [AllProductsPerCustomerLimit] >= 1))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Promotions_Scope",
                table: "Promotions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Promotions_Scope",
                table: "Promotions",
                sql: "([Scope] = 'selected' AND [AllProductsPercent] IS NULL AND [AllProductsQuantityLimit] IS NULL AND [AllProductsPerCustomerLimit] IS NULL) OR ([Scope] = 'all_products' AND [AllProductsPercent] IS NOT NULL AND [AllProductsPercent] BETWEEN 1 AND 90 AND (([Kind] = 'flash' AND [AllProductsQuantityLimit] IS NOT NULL AND [AllProductsQuantityLimit] >= 1) OR ([Kind] <> 'flash' AND [AllProductsQuantityLimit] IS NULL)) AND ([AllProductsPerCustomerLimit] IS NULL OR [AllProductsPerCustomerLimit] >= 1))");
        }
    }
}
