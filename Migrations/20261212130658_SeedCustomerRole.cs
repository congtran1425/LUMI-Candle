using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class SeedCustomerRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [AspNetRoles] WHERE [NormalizedName] = N'CUSTOMER')
                BEGIN
                    INSERT INTO [AspNetRoles] ([Id], [Name], [NormalizedName], [ConcurrencyStamp])
                    VALUES (
                        N'3baa1b9c-cd95-4d3c-a21a-7e44e77aaeb8',
                        N'Customer',
                        N'CUSTOMER',
                        N'00ee939e-c8c0-4f40-9abb-ff8df2effaaa'
                    );
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep an in-use role so a rollback preserves existing Customer memberships.
            migrationBuilder.Sql("""
                DELETE FROM [AspNetRoles]
                WHERE [Id] = N'3baa1b9c-cd95-4d3c-a21a-7e44e77aaeb8'
                    AND [NormalizedName] = N'CUSTOMER'
                    AND NOT EXISTS (SELECT 1 FROM [AspNetUserRoles] WHERE [RoleId] = [AspNetRoles].[Id])
                    AND NOT EXISTS (SELECT 1 FROM [AspNetRoleClaims] WHERE [RoleId] = [AspNetRoles].[Id]);
                """);
        }
    }
}
