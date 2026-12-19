using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class AddVoucherCheckout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_TotalAmount_Matches",
                table: "Orders");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "Orders",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "VoucherCode",
                table: "Orders",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Vouchers",
                columns: table => new
                {
                    VoucherId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    DiscountType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    DiscountValue = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    MaxDiscountAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                    MinOrderSubtotal = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    StartsAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UsageLimit = table.Column<int>(type: "int", nullable: true),
                    PerCustomerLimit = table.Column<int>(type: "int", nullable: false),
                    UsedCount = table.Column<int>(type: "int", nullable: false),
                    Audience = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RequiresLogin = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vouchers", x => x.VoucherId);
                    table.CheckConstraint("CK_Vouchers_Dates", "[EndsAt] > [StartsAt]");
                    table.CheckConstraint("CK_Vouchers_Discount", "[DiscountType] IN ('percent', 'fixed', 'free_shipping') AND [DiscountValue] >= 0 AND ([DiscountType] <> 'percent' OR [DiscountValue] BETWEEN 1 AND 100) AND ([MaxDiscountAmount] IS NULL OR ([DiscountType] = 'percent' AND [MaxDiscountAmount] >= 0))");
                    table.CheckConstraint("CK_Vouchers_LoginForAudience", "[Audience] IN ('all', 'new_customer', 'loyal') AND ([Audience] = 'all' OR [RequiresLogin] = 1)");
                    table.CheckConstraint("CK_Vouchers_Usage", "[MinOrderSubtotal] >= 0 AND [PerCustomerLimit] >= 1 AND [UsedCount] >= 0 AND ([UsageLimit] IS NULL OR [UsageLimit] >= 1)");
                });

            migrationBuilder.CreateTable(
                name: "VoucherRedemptions",
                columns: table => new
                {
                    VoucherRedemptionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VoucherId = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    CustomerUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    PhoneNormalized = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    IsSandbox = table.Column<bool>(type: "bit", nullable: false),
                    RedeemedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReleasedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VoucherRedemptions", x => x.VoucherRedemptionId);
                    table.CheckConstraint("CK_VoucherRedemptions_Discount", "[DiscountAmount] >= 0");
                    table.ForeignKey(
                        name: "FK_VoucherRedemptions_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "OrderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VoucherRedemptions_Vouchers_VoucherId",
                        column: x => x.VoucherId,
                        principalTable: "Vouchers",
                        principalColumn: "VoucherId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_TotalAmount_Matches",
                table: "Orders",
                sql: "[TotalAmount] IS NULL OR ([ShippingFee] >= 0 AND [TotalAmount] = [Subtotal] + [ShippingFee] - [DiscountAmount])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_VoucherDiscount",
                table: "Orders",
                sql: "[DiscountAmount] >= 0 AND [DiscountAmount] <= [Subtotal] + ISNULL([ShippingFee], 0) AND ([VoucherCode] IS NOT NULL OR [DiscountAmount] = 0)");

            migrationBuilder.CreateIndex(
                name: "IX_VoucherRedemptions_OrderId",
                table: "VoucherRedemptions",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VoucherRedemptions_VoucherId_IsSandbox_CustomerUserId",
                table: "VoucherRedemptions",
                columns: new[] { "VoucherId", "IsSandbox", "CustomerUserId" },
                filter: "[ReleasedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VoucherRedemptions_VoucherId_IsSandbox_PhoneNormalized",
                table: "VoucherRedemptions",
                columns: new[] { "VoucherId", "IsSandbox", "PhoneNormalized" },
                filter: "[ReleasedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Vouchers_Code",
                table: "Vouchers",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Vouchers_IsActive_EndsAt",
                table: "Vouchers",
                columns: new[] { "IsActive", "EndsAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VoucherRedemptions");

            migrationBuilder.DropTable(
                name: "Vouchers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_TotalAmount_Matches",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_VoucherDiscount",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "VoucherCode",
                table: "Orders");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_TotalAmount_Matches",
                table: "Orders",
                sql: "[TotalAmount] IS NULL OR ([ShippingFee] >= 0 AND [TotalAmount] = [Subtotal] + [ShippingFee])");
        }
    }
}
