using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class MoveProductImagesToDefaults : Migration
    {
        private const string Legacy = "/images/lumi/";
        private const string Defaults = "/images/products/defaults/";

        protected override void Up(MigrationBuilder migrationBuilder) => Move(migrationBuilder, Legacy, Defaults);

        protected override void Down(MigrationBuilder migrationBuilder) => Move(migrationBuilder, Defaults, Legacy);

        private static void Move(MigrationBuilder migrationBuilder, string from, string to)
        {
            // Keep custom uploads and removed photos intact, including on seeded products.
            migrationBuilder.Sql($"""
                UPDATE p
                SET [ImagePath] = N'{to}' + bundled.[FileName]
                FROM [Products] AS p
                INNER JOIN (VALUES
                    (N'CANDLE-LAV-001.png'), (N'CANDLE-VAN-002.png'), (N'CANDLE-ROS-003.png'),
                    (N'CANDLE-CIT-004.png'), (N'CANDLE-COF-005.png'), (N'CANDLE-SAN-006.png'),
                    (N'CANDLE-BLD-007.png'), (N'CANDLE-BLD-008.png'), (N'CANDLE-BLD-009.png'),
                    (N'CANDLE-GFT-010.png')
                ) AS bundled([FileName]) ON p.[ImagePath] = N'{from}' + bundled.[FileName];
                """);
        }
    }
}
