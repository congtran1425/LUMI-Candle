using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class CheckoutDeliveryAndZaloPay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_PaymentMethod_COD",
                table: "Orders");

            migrationBuilder.AddColumn<string>(
                name: "RecipientEmail",
                table: "Orders",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingMethodCode",
                table: "Orders",
                type: "varchar(24)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingMethodName",
                table: "Orders",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ZaloPayPayments",
                columns: table => new
                {
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    AppTransactionId = table.Column<string>(type: "varchar(40)", nullable: false),
                    State = table.Column<string>(type: "varchar(12)", nullable: false),
                    QrCode = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    OrderUrl = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    NextQueryAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ProviderTransactionId = table.Column<long>(type: "bigint", nullable: true),
                    PaidAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ZaloPayPayments", x => x.OrderId);
                    table.CheckConstraint("CK_ZaloPayPayments_State", "[State] IN ('pending', 'paid', 'expired', 'review')");
                    table.ForeignKey(
                        name: "FK_ZaloPayPayments_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "OrderId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_CheckoutDelivery",
                table: "Orders",
                sql: "([ShippingMethodCode] IS NULL AND [ShippingMethodName] IS NULL AND [PaymentMethod] = 'COD') OR ([ShippingMethodCode] IS NOT NULL AND [ShippingMethodName] IS NOT NULL AND [RecipientEmail] IS NOT NULL AND [ShippingFee] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_PaymentMethod",
                table: "Orders",
                sql: "[PaymentMethod] IN ('COD', 'ZALOPAY')");

            migrationBuilder.CreateIndex(
                name: "IX_ZaloPayPayments_AppTransactionId",
                table: "ZaloPayPayments",
                column: "AppTransactionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ZaloPayPayments_ProviderTransactionId",
                table: "ZaloPayPayments",
                column: "ProviderTransactionId",
                unique: true,
                filter: "[ProviderTransactionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ZaloPayPayments_State_NextQueryAt",
                table: "ZaloPayPayments",
                columns: new[] { "State", "NextQueryAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ZaloPayPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_CheckoutDelivery",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_PaymentMethod",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "RecipientEmail",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ShippingMethodCode",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ShippingMethodName",
                table: "Orders");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_PaymentMethod_COD",
                table: "Orders",
                sql: "[PaymentMethod] = 'COD'");
        }
    }
}
