using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class CustomerOrdersByPhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PhoneNormalized",
                table: "Orders",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneNormalized",
                table: "CustomerProfiles",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            const string backfill = """
                DECLARE @separators nvarchar(40) = N'.-() ' + NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12)
                    + NCHAR(13) + NCHAR(133) + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193)
                    + NCHAR(8194) + NCHAR(8195) + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199)
                    + NCHAR(8200) + NCHAR(8201) + NCHAR(8202) + NCHAR(8232) + NCHAR(8233)
                    + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);

                WITH PhoneRows AS (
                    SELECT OrderId, NULL AS UserId, Phone FROM dbo.Orders
                    UNION ALL
                    SELECT NULL, UserId, Phone FROM dbo.CustomerProfiles
                )
                SELECT source.OrderId, source.UserId, CONVERT(nvarchar(20), normalized.Number) AS PhoneNormalized
                INTO #CustomerPhoneBackfill
                FROM PhoneRows AS source
                CROSS APPLY (VALUES (REPLACE(TRANSLATE(source.Phone COLLATE Latin1_General_100_BIN2,
                    @separators, REPLICATE(N' ', DATALENGTH(@separators) / 2)), N' ', N''))) AS compact(Number)
                CROSS APPLY (VALUES (CASE
                    WHEN LEFT(compact.Number, 3) = N'+84' THEN N'0' + SUBSTRING(compact.Number, 4, 24)
                    WHEN LEFT(compact.Number, 2) = N'84' THEN N'0' + SUBSTRING(compact.Number, 3, 24)
                    ELSE compact.Number END)) AS normalized(Number)
                WHERE LEN(normalized.Number) = 10 AND LEFT(normalized.Number, 1) = N'0'
                    AND normalized.Number NOT LIKE N'%[^0-9]%';

                UPDATE orders SET PhoneNormalized = normalized.PhoneNormalized
                FROM dbo.Orders AS orders
                INNER JOIN #CustomerPhoneBackfill AS normalized ON normalized.OrderId = orders.OrderId;

                -- Account creation times are unavailable. Retain the earliest recorded profile update,
                -- leave other copies unmatched and keep their original phone strings.
                WITH RankedProfiles AS (
                    SELECT profile.UserId, normalized.PhoneNormalized,
                        ROW_NUMBER() OVER (PARTITION BY normalized.PhoneNormalized
                            ORDER BY CASE WHEN profile.UpdatedAt IS NULL THEN 1 ELSE 0 END,
                                profile.UpdatedAt, profile.UserId) AS Rank
                    FROM dbo.CustomerProfiles AS profile
                    INNER JOIN #CustomerPhoneBackfill AS normalized ON normalized.UserId = profile.UserId
                )
                UPDATE profile SET PhoneNormalized = ranked.PhoneNormalized
                FROM dbo.CustomerProfiles AS profile
                INNER JOIN RankedProfiles AS ranked ON ranked.UserId = profile.UserId AND ranked.Rank = 1;

                DROP TABLE #CustomerPhoneBackfill;
                """;
            migrationBuilder.Sql($"EXEC(N'{backfill.Replace("'", "''")}');");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PhoneNormalized_CustomerUserId",
                table: "Orders",
                columns: new[] { "PhoneNormalized", "CustomerUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerProfiles_PhoneNormalized",
                table: "CustomerProfiles",
                column: "PhoneNormalized",
                unique: true,
                filter: "[PhoneNormalized] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_PhoneNormalized_CustomerUserId",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_CustomerProfiles_PhoneNormalized",
                table: "CustomerProfiles");

            migrationBuilder.DropColumn(
                name: "PhoneNormalized",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PhoneNormalized",
                table: "CustomerProfiles");
        }
    }
}
