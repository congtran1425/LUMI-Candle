using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LUMI_Candle.Migrations
{
    /// <inheritdoc />
    public partial class AddBlog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Title",
                table: "RelaxArticles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(150)",
                oldMaxLength: 150);

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "RelaxArticles",
                type: "nvarchar(220)",
                maxLength: 220,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "Excerpt",
                table: "RelaxArticles",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(350)",
                oldMaxLength: 350);

            migrationBuilder.AlterColumn<string>(
                name: "Category",
                table: "RelaxArticles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(60)",
                oldMaxLength: 60);

            migrationBuilder.AddColumn<bool>(
                name: "AllowComments",
                table: "RelaxArticles",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthorName",
                table: "RelaxArticles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "Đội ngũ Lumi");

            migrationBuilder.AddColumn<string>(
                name: "AuthorUserId",
                table: "RelaxArticles",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BlogCategoryId",
                table: "RelaxArticles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentJson",
                table: "RelaxArticles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CoverAlt",
                table: "RelaxArticles",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "RelaxArticles",
                type: "datetimeoffset",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "HeadingsJson",
                table: "RelaxArticles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SeoDescription",
                table: "RelaxArticles",
                type: "nvarchar(170)",
                maxLength: 170,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoTitle",
                table: "RelaxArticles",
                type: "nvarchar(70)",
                maxLength: 70,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowToc",
                table: "RelaxArticles",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TrashedAt",
                table: "RelaxArticles",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WordCount",
                table: "RelaxArticles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "WorkingDraftJson",
                table: "RelaxArticles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerUserId",
                table: "Orders",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Status",
                table: "RelaxArticles",
                type: "tinyint",
                nullable: false,
                computedColumnSql: "CONVERT(tinyint, CASE WHEN [TrashedAt] IS NOT NULL THEN 2 WHEN [PublishedAt] IS NOT NULL THEN 1 ELSE 0 END)",
                stored: true);

            migrationBuilder.CreateTable(
                name: "BlogArticleProducts",
                columns: table => new
                {
                    ArticleId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsMentioned = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogArticleProducts", x => new { x.ArticleId, x.ProductId });
                    table.ForeignKey(
                        name: "FK_BlogArticleProducts_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "ProductId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BlogArticleProducts_RelaxArticles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "RelaxArticles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BlogArticleSlugAliases",
                columns: table => new
                {
                    Slug = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: false),
                    ArticleId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogArticleSlugAliases", x => x.Slug);
                    table.ForeignKey(
                        name: "FK_BlogArticleSlugAliases_RelaxArticles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "RelaxArticles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BlogArticleViews",
                columns: table => new
                {
                    ArticleId = table.Column<int>(type: "int", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Count = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogArticleViews", x => new { x.ArticleId, x.Day });
                    table.ForeignKey(
                        name: "FK_BlogArticleViews_RelaxArticles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "RelaxArticles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BlogBlockedUsers",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    BlockedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    BlockedByUserId = table.Column<string>(type: "nvarchar(450)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogBlockedUsers", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_BlogBlockedUsers_AspNetUsers_BlockedByUserId",
                        column: x => x.BlockedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BlogBlockedUsers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "BlogCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Slug = table.Column<string>(type: "varchar(120)", unicode: false, maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ColorKey = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    CoverImagePath = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsVisible = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BlogComments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ArticleId = table.Column<int>(type: "int", nullable: false),
                    ParentCommentId = table.Column<int>(type: "int", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    AuthorName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    IsAuthorReply = table.Column<bool>(type: "bit", nullable: false),
                    SpamReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsVerifiedBuyer = table.Column<bool>(type: "bit", nullable: false),
                    LikeCount = table.Column<int>(type: "int", nullable: false),
                    IpHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ModeratedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ModeratedByUserId = table.Column<string>(type: "nvarchar(450)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogComments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BlogComments_AspNetUsers_ModeratedByUserId",
                        column: x => x.ModeratedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BlogComments_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BlogComments_BlogComments_ParentCommentId",
                        column: x => x.ParentCommentId,
                        principalTable: "BlogComments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BlogComments_RelaxArticles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "RelaxArticles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BlogReactions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ArticleId = table.Column<int>(type: "int", nullable: false),
                    ReactionType = table.Column<byte>(type: "tinyint", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    VisitorKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogReactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BlogReactions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BlogReactions_RelaxArticles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "RelaxArticles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BlogSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    RequireApproval = table.Column<bool>(type: "bit", nullable: false),
                    AutoApproveBuyers = table.Column<bool>(type: "bit", nullable: false),
                    HoldCommentsWithLinks = table.Column<bool>(type: "bit", nullable: false),
                    AllowGuestComments = table.Column<bool>(type: "bit", nullable: false),
                    BlockedKeywords = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BlogCommentLikes",
                columns: table => new
                {
                    CommentId = table.Column<int>(type: "int", nullable: false),
                    VisitorKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlogCommentLikes", x => new { x.CommentId, x.VisitorKey });
                    table.ForeignKey(
                        name: "FK_BlogCommentLikes_BlogComments_CommentId",
                        column: x => x.CommentId,
                        principalTable: "BlogComments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "BlogSettings",
                columns: new[] { "Id", "AllowGuestComments", "AutoApproveBuyers", "BlockedKeywords", "HoldCommentsWithLinks", "RequireApproval" },
                values: new object[] { 1, false, true, "", true, true });

            migrationBuilder.CreateIndex(
                name: "IX_RelaxArticles_AuthorUserId",
                table: "RelaxArticles",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RelaxArticles_BlogCategoryId",
                table: "RelaxArticles",
                column: "BlogCategoryId");

            // Backfill in place so existing article IDs, slugs, publication dates, and content survive.
            // Dynamic SQL keeps this usable in EF's idempotent migration script on a clean database.
            migrationBuilder.Sql("""
                EXEC(N'
                    INSERT dbo.BlogCategories ([Name], Slug, [Description], ColorKey, SortOrder, IsVisible, CreatedAt, UpdatedAt)
                    VALUES (N''Câu chuyện Lumi'', ''cau-chuyen-lumi'', N''Hành trình và con người của Lumi.'', ''rose'', 0, 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                           (N''Mẹo dùng nến'', ''meo-dung-nen'', N''Cách thắp và chăm sóc nến.'', ''sand'', 1, 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                           (N''Chăm sóc tinh thần'', ''cham-soc-tinh-than'', N''Những thói quen nhỏ để sống chậm.'', ''sage'', 2, 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());

                    INSERT dbo.BlogCategories ([Name], Slug, ColorKey, SortOrder, IsVisible, CreatedAt, UpdatedAt)
                    SELECT Category, CONCAT(''chu-de-'', MIN(Id)), ''stone'', 3, 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
                    FROM dbo.RelaxArticles a
                    WHERE Category <> N'''' AND NOT EXISTS (SELECT 1 FROM dbo.BlogCategories c WHERE c.[Name] = a.Category)
                    GROUP BY a.Category;

                    UPDATE a SET BlogCategoryId = c.Id, CreatedAt = COALESCE(a.PublishedAt, a.UpdatedAt),
                        CoverAlt = CASE WHEN a.CoverPath <> N'''' THEN a.Title ELSE NULL END,
                        ContentJson = COALESCE(paragraphs.Json, N''[]''), HeadingsJson = N''[]''
                    FROM dbo.RelaxArticles a
                    LEFT JOIN dbo.BlogCategories c ON c.[Name] = a.Category
                    OUTER APPLY (
                        SELECT (
                            SELECT N''paragraph'' AS [type],
                                REPLACE(REPLACE(REPLACE(TRIM(s.value), N''&'', N''&amp;''), N''<'', N''&lt;''), N''>'', N''&gt;'') AS [data.html]
                            FROM STRING_SPLIT(REPLACE(a.Body, NCHAR(13), N''''), NCHAR(10), 1) s
                            WHERE TRIM(s.value) <> N''''
                            ORDER BY s.ordinal
                            FOR JSON PATH
                        ) AS Json
                    ) paragraphs;

                    WITH features AS (
                        SELECT Id, IsFeatured, ROW_NUMBER() OVER (ORDER BY
                            CASE WHEN PublishedAt IS NULL THEN 1 ELSE 0 END, PublishedAt DESC, Id) AS position
                        FROM dbo.RelaxArticles WHERE IsFeatured = 1
                    )
                    UPDATE features SET IsFeatured = 0 WHERE position > 1;
                ');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RelaxArticles_IsFeatured",
                table: "RelaxArticles",
                column: "IsFeatured",
                unique: true,
                filter: "[IsFeatured] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_RelaxArticles_Status_PublishedAt",
                table: "RelaxArticles",
                columns: new[] { "Status", "PublishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CustomerUserId_Status",
                table: "Orders",
                columns: new[] { "CustomerUserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_BlogArticleProducts_ProductId",
                table: "BlogArticleProducts",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_BlogArticleSlugAliases_ArticleId",
                table: "BlogArticleSlugAliases",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_BlogArticleViews_Day",
                table: "BlogArticleViews",
                column: "Day");

            migrationBuilder.CreateIndex(
                name: "IX_BlogBlockedUsers_BlockedByUserId",
                table: "BlogBlockedUsers",
                column: "BlockedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BlogCategories_Name",
                table: "BlogCategories",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BlogCategories_Slug",
                table: "BlogCategories",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BlogComments_ArticleId_Status_CreatedAt",
                table: "BlogComments",
                columns: new[] { "ArticleId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BlogComments_ModeratedByUserId",
                table: "BlogComments",
                column: "ModeratedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BlogComments_ParentCommentId",
                table: "BlogComments",
                column: "ParentCommentId");

            migrationBuilder.CreateIndex(
                name: "IX_BlogComments_Status_CreatedAt",
                table: "BlogComments",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BlogComments_UserId",
                table: "BlogComments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_BlogReactions_ArticleId_VisitorKey",
                table: "BlogReactions",
                columns: new[] { "ArticleId", "VisitorKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BlogReactions_CreatedAt",
                table: "BlogReactions",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_BlogReactions_UserId",
                table: "BlogReactions",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_AspNetUsers_CustomerUserId",
                table: "Orders",
                column: "CustomerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_RelaxArticles_AspNetUsers_AuthorUserId",
                table: "RelaxArticles",
                column: "AuthorUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_RelaxArticles_BlogCategories_BlogCategoryId",
                table: "RelaxArticles",
                column: "BlogCategoryId",
                principalTable: "BlogCategories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.RelaxArticles WHERE DATALENGTH(Title) > 300 OR DATALENGTH(Slug) > 240
                    OR DATALENGTH(Excerpt) > 700 OR DATALENGTH(Category) > 120)
                    THROW 51038, N'Some blog articles exceed the previous schema limits. Export these articles before reverting AddBlog.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_AspNetUsers_CustomerUserId",
                table: "Orders");

            migrationBuilder.DropForeignKey(
                name: "FK_RelaxArticles_AspNetUsers_AuthorUserId",
                table: "RelaxArticles");

            migrationBuilder.DropForeignKey(
                name: "FK_RelaxArticles_BlogCategories_BlogCategoryId",
                table: "RelaxArticles");

            migrationBuilder.DropTable(
                name: "BlogArticleProducts");

            migrationBuilder.DropTable(
                name: "BlogArticleSlugAliases");

            migrationBuilder.DropTable(
                name: "BlogArticleViews");

            migrationBuilder.DropTable(
                name: "BlogBlockedUsers");

            migrationBuilder.DropTable(
                name: "BlogCategories");

            migrationBuilder.DropTable(
                name: "BlogCommentLikes");

            migrationBuilder.DropTable(
                name: "BlogReactions");

            migrationBuilder.DropTable(
                name: "BlogSettings");

            migrationBuilder.DropTable(
                name: "BlogComments");

            migrationBuilder.DropIndex(
                name: "IX_RelaxArticles_AuthorUserId",
                table: "RelaxArticles");

            migrationBuilder.DropIndex(
                name: "IX_RelaxArticles_BlogCategoryId",
                table: "RelaxArticles");

            migrationBuilder.DropIndex(
                name: "IX_RelaxArticles_IsFeatured",
                table: "RelaxArticles");

            migrationBuilder.DropIndex(
                name: "IX_RelaxArticles_Status_PublishedAt",
                table: "RelaxArticles");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CustomerUserId_Status",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "AllowComments",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "AuthorName",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "BlogCategoryId",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "ContentJson",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "CoverAlt",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "HeadingsJson",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "SeoDescription",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "SeoTitle",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "ShowToc",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "TrashedAt",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "WordCount",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "WorkingDraftJson",
                table: "RelaxArticles");

            migrationBuilder.DropColumn(
                name: "CustomerUserId",
                table: "Orders");

            migrationBuilder.AlterColumn<string>(
                name: "Title",
                table: "RelaxArticles",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "RelaxArticles",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(220)",
                oldMaxLength: 220);

            migrationBuilder.AlterColumn<string>(
                name: "Excerpt",
                table: "RelaxArticles",
                type: "nvarchar(350)",
                maxLength: 350,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(400)",
                oldMaxLength: 400);

            migrationBuilder.AlterColumn<string>(
                name: "Category",
                table: "RelaxArticles",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);
        }
    }
}
