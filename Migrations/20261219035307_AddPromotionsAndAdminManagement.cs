using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class AddPromotionsAndAdminManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OrderItems_OrderId_VariantId",
                table: "OrderItems");

            migrationBuilder.AddColumn<string>(
                name: "ColorHex",
                table: "ScentGroups",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "ScentGroups",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SortOrder",
                table: "ScentGroups",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "ScentGroups",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalUnitPrice",
                table: "OrderItems",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PromotionId",
                table: "OrderItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PromotionNameSnapshot",
                table: "OrderItems",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SortOrder",
                table: "Categories",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Categories",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSignInAt",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockReason",
                table: "AspNetUsers",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LockedAt",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockedByUserId",
                table: "AspNetUsers",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Promotions",
                columns: table => new
                {
                    PromotionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Scope = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AllProductsPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    AllProductsQuantityLimit = table.Column<int>(type: "int", nullable: true),
                    AllProductsPerCustomerLimit = table.Column<int>(type: "int", nullable: true),
                    StartsAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Promotions", x => x.PromotionId);
                    table.CheckConstraint("CK_Promotions_Interval", "([EndsAt] IS NOT NULL AND [EndsAt] > [StartsAt]) OR ([EndsAt] IS NULL AND [Kind] = 'normal')");
                    table.CheckConstraint("CK_Promotions_Kind", "[Kind] IN ('normal', 'seasonal', 'flash')");
                    table.CheckConstraint("CK_Promotions_Scope", "([Scope] = 'selected' AND [AllProductsPercent] IS NULL AND [AllProductsQuantityLimit] IS NULL AND [AllProductsPerCustomerLimit] IS NULL) OR ([Scope] = 'all_products' AND [AllProductsPercent] IS NOT NULL AND [AllProductsPercent] BETWEEN 1 AND 90 AND (([Kind] = 'flash' AND [AllProductsQuantityLimit] IS NOT NULL AND [AllProductsQuantityLimit] >= 1) OR ([Kind] <> 'flash' AND [AllProductsQuantityLimit] IS NULL)) AND ([AllProductsPerCustomerLimit] IS NULL OR [AllProductsPerCustomerLimit] >= 1))");
                });

            migrationBuilder.CreateTable(
                name: "PromotionItems",
                columns: table => new
                {
                    PromotionItemId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PromotionId = table.Column<int>(type: "int", nullable: false),
                    VariantId = table.Column<int>(type: "int", nullable: false),
                    SalePrice = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    QuantityLimit = table.Column<int>(type: "int", nullable: true),
                    PerCustomerLimit = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromotionItems", x => x.PromotionItemId);
                    table.CheckConstraint("CK_PromotionItems_Amounts", "[SalePrice] > 0 AND ([QuantityLimit] IS NULL OR [QuantityLimit] >= 1) AND ([PerCustomerLimit] IS NULL OR [PerCustomerLimit] >= 1)");
                    table.ForeignKey(
                        name: "FK_PromotionItems_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "VariantId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PromotionItems_Promotions_PromotionId",
                        column: x => x.PromotionId,
                        principalTable: "Promotions",
                        principalColumn: "PromotionId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "CategoryId",
                keyValue: 1,
                column: "UpdatedAt",
                value: null);

            migrationBuilder.UpdateData(
                table: "Categories",
                keyColumn: "CategoryId",
                keyValue: 2,
                columns: new[] { "SortOrder", "UpdatedAt" },
                values: new object[] { 1, null });

            migrationBuilder.UpdateData(
                table: "ScentGroups",
                keyColumn: "ScentGroupId",
                keyValue: 1,
                columns: new[] { "ColorHex", "Notes", "UpdatedAt" },
                values: new object[] { "#b9c4a7", "Lavender, bạc hà, khuynh diệp", null });

            migrationBuilder.UpdateData(
                table: "ScentGroups",
                keyColumn: "ScentGroupId",
                keyValue: 2,
                columns: new[] { "ColorHex", "Notes", "SortOrder", "UpdatedAt" },
                values: new object[] { "#e2b98f", "Vanilla, quế, caramel", 1, null });

            migrationBuilder.UpdateData(
                table: "ScentGroups",
                keyColumn: "ScentGroupId",
                keyValue: 3,
                columns: new[] { "ColorHex", "Notes", "SortOrder", "UpdatedAt" },
                values: new object[] { "#e8b9bd", "Hoa hồng, nhài, mẫu đơn", 2, null });

            migrationBuilder.UpdateData(
                table: "ScentGroups",
                keyColumn: "ScentGroupId",
                keyValue: 4,
                columns: new[] { "ColorHex", "Notes", "SortOrder", "UpdatedAt" },
                values: new object[] { "#f0d58c", "Cam, chanh, trà xanh", 3, null });

            migrationBuilder.UpdateData(
                table: "ScentGroups",
                keyColumn: "ScentGroupId",
                keyValue: 5,
                columns: new[] { "ColorHex", "Notes", "SortOrder", "UpdatedAt" },
                values: new object[] { "#a98b74", "Đàn hương, tuyết tùng, trầm", 4, null });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ScentGroups_ColorHex",
                table: "ScentGroups",
                sql: "[ColorHex] IS NULL OR (DATALENGTH([ColorHex]) = 14 AND [ColorHex] COLLATE Latin1_General_100_BIN2 LIKE N'#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]')");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CustomerUserId_OrderDate",
                table: "Orders",
                columns: new[] { "CustomerUserId", "OrderDate" });

            // Identity has no prior creation timestamp. Use the first recorded order when available.
            migrationBuilder.Sql("""
                EXEC(N'
                    UPDATE customer
                    SET CreatedAt = firstOrder.OrderDate
                    FROM dbo.AspNetUsers AS customer
                    CROSS APPLY (
                        SELECT MIN(orders.OrderDate) AS OrderDate
                        FROM dbo.Orders AS orders
                        WHERE orders.CustomerUserId = customer.Id
                    ) AS firstOrder
                    WHERE firstOrder.OrderDate IS NOT NULL;
                ');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_OrderId_VariantId_PromotionId",
                table: "OrderItems",
                columns: new[] { "OrderId", "VariantId", "PromotionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_PromotionId_VariantId",
                table: "OrderItems",
                columns: new[] { "PromotionId", "VariantId" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionItems_PromotionId_VariantId",
                table: "PromotionItems",
                columns: new[] { "PromotionId", "VariantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PromotionItems_VariantId",
                table: "PromotionItems",
                column: "VariantId");

            migrationBuilder.CreateIndex(
                name: "IX_Promotions_IsActive_StartsAt_EndsAt",
                table: "Promotions",
                columns: new[] { "IsActive", "StartsAt", "EndsAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItems_Promotions_PromotionId",
                table: "OrderItems",
                column: "PromotionId",
                principalTable: "Promotions",
                principalColumn: "PromotionId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderItems_Promotions_PromotionId",
                table: "OrderItems");

            migrationBuilder.DropTable(
                name: "PromotionItems");

            migrationBuilder.DropTable(
                name: "Promotions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ScentGroups_ColorHex",
                table: "ScentGroups");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CustomerUserId_OrderDate",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_OrderId_VariantId_PromotionId",
                table: "OrderItems");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_PromotionId_VariantId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "ColorHex",
                table: "ScentGroups");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "ScentGroups");

            migrationBuilder.DropColumn(
                name: "SortOrder",
                table: "ScentGroups");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "ScentGroups");

            migrationBuilder.DropColumn(
                name: "OriginalUnitPrice",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "PromotionId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "PromotionNameSnapshot",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "SortOrder",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LastSignInAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LockReason",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LockedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LockedByUserId",
                table: "AspNetUsers");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_OrderId_VariantId",
                table: "OrderItems",
                columns: new[] { "OrderId", "VariantId" },
                unique: true);
        }
    }
}
