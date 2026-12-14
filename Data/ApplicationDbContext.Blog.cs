using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Database.Blog;
using LUMI_Candle.Models.Identity;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Data;

public sealed partial class ApplicationDbContext
{
    public DbSet<BlogCategory> BlogCategories => Set<BlogCategory>();
    public DbSet<BlogArticleProduct> BlogArticleProducts => Set<BlogArticleProduct>();
    public DbSet<BlogArticleSlugAlias> BlogArticleSlugAliases => Set<BlogArticleSlugAlias>();
    public DbSet<BlogArticleView> BlogArticleViews => Set<BlogArticleView>();
    public DbSet<BlogComment> BlogComments => Set<BlogComment>();
    public DbSet<BlogReaction> BlogReactions => Set<BlogReaction>();
    public DbSet<BlogCommentLike> BlogCommentLikes => Set<BlogCommentLike>();
    public DbSet<BlogSettings> BlogSettings => Set<BlogSettings>();
    public DbSet<BlogBlockedUser> BlogBlockedUsers => Set<BlogBlockedUser>();

    private static void ConfigureBlog(ModelBuilder modelBuilder)
    {
        var categories = modelBuilder.Entity<BlogCategory>();
        categories.Property(x => x.Name).HasMaxLength(100);
        categories.Property(x => x.Slug).HasMaxLength(120).IsUnicode(false);
        categories.Property(x => x.Description).HasMaxLength(300);
        categories.Property(x => x.ColorKey).HasMaxLength(20).IsUnicode(false);
        categories.Property(x => x.CoverImagePath).HasMaxLength(300);
        categories.HasIndex(x => x.Name).IsUnique();
        categories.HasIndex(x => x.Slug).IsUnique();

        var articles = modelBuilder.Entity<RelaxArticleEntry>();
        articles.Property(x => x.AuthorName).HasMaxLength(100);
        articles.Property(x => x.CoverAlt).HasMaxLength(250);
        articles.Property(x => x.AllowComments).HasDefaultValue(true).HasSentinel(true);
        articles.Property(x => x.ShowToc).HasDefaultValue(true).HasSentinel(true);
        articles.Property(x => x.AuthorName).HasDefaultValue("Đội ngũ Lumi");
        articles.Property(x => x.Status).HasComputedColumnSql(
            "CONVERT(tinyint, CASE WHEN [TrashedAt] IS NOT NULL THEN 2 WHEN [PublishedAt] IS NOT NULL THEN 1 ELSE 0 END)", stored: true);
        articles.HasIndex(x => x.IsFeatured).IsUnique().HasFilter("[IsFeatured] = 1");
        articles.Property(x => x.SeoTitle).HasMaxLength(70);
        articles.Property(x => x.SeoDescription).HasMaxLength(170);
        articles.HasOne(x => x.BlogCategory).WithMany().HasForeignKey(x => x.BlogCategoryId).OnDelete(DeleteBehavior.Restrict);
        articles.HasOne<CustomerUser>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.NoAction);
        articles.HasIndex(x => new { x.Status, x.PublishedAt });

        var products = modelBuilder.Entity<BlogArticleProduct>();
        products.HasKey(x => new { x.ArticleId, x.ProductId });
        products.HasOne(x => x.Article).WithMany(x => x.RelatedProducts).HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);
        products.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);

        var aliases = modelBuilder.Entity<BlogArticleSlugAlias>();
        aliases.HasKey(x => x.Slug);
        aliases.Property(x => x.Slug).HasMaxLength(RelaxArticleEntry.SlugLimit);
        aliases.HasOne<RelaxArticleEntry>().WithMany().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);

        var orders = modelBuilder.Entity<Order>();
        orders.HasOne<CustomerUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.SetNull);
        orders.HasIndex(x => new { x.CustomerUserId, x.Status });

        var views = modelBuilder.Entity<BlogArticleView>();
        views.HasKey(x => new { x.ArticleId, x.Day });
        views.HasIndex(x => x.Day);
        views.HasOne<RelaxArticleEntry>().WithMany().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);

        var comments = modelBuilder.Entity<BlogComment>();
        comments.Property(x => x.AuthorName).HasMaxLength(100);
        comments.Property(x => x.Content).HasMaxLength(2000);
        comments.Property(x => x.SpamReason).HasMaxLength(200);
        comments.Property(x => x.IpHash).HasMaxLength(64).IsUnicode(false);
        comments.HasOne(x => x.Article).WithMany().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);
        comments.HasOne(x => x.ParentComment).WithMany().HasForeignKey(x => x.ParentCommentId).OnDelete(DeleteBehavior.NoAction);
        comments.HasOne<CustomerUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        comments.HasOne<CustomerUser>().WithMany().HasForeignKey(x => x.ModeratedByUserId).OnDelete(DeleteBehavior.NoAction);
        comments.HasIndex(x => new { x.ArticleId, x.Status, x.CreatedAt });
        comments.HasIndex(x => new { x.Status, x.CreatedAt });

        var reactions = modelBuilder.Entity<BlogReaction>();
        reactions.Property(x => x.VisitorKey).HasMaxLength(64).IsUnicode(false);
        reactions.HasOne<RelaxArticleEntry>().WithMany().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);
        reactions.HasOne<CustomerUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        reactions.HasIndex(x => new { x.ArticleId, x.VisitorKey }).IsUnique();
        reactions.HasIndex(x => x.CreatedAt);

        var likes = modelBuilder.Entity<BlogCommentLike>();
        likes.HasKey(x => new { x.CommentId, x.VisitorKey });
        likes.Property(x => x.VisitorKey).HasMaxLength(64).IsUnicode(false);
        likes.HasOne<BlogComment>().WithMany().HasForeignKey(x => x.CommentId).OnDelete(DeleteBehavior.Cascade);

        var settings = modelBuilder.Entity<BlogSettings>();
        settings.Property(x => x.Id).ValueGeneratedNever();
        settings.Property(x => x.BlockedKeywords).HasMaxLength(1000);
        settings.HasData(new BlogSettings());

        var blockedUsers = modelBuilder.Entity<BlogBlockedUser>();
        blockedUsers.HasKey(x => x.UserId);
        blockedUsers.HasOne<CustomerUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        blockedUsers.HasOne<CustomerUser>().WithMany().HasForeignKey(x => x.BlockedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
