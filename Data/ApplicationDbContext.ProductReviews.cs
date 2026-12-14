using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Data;

public sealed partial class ApplicationDbContext
{
    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<ProductReviewVote> ProductReviewVotes => Set<ProductReviewVote>();

    private static void ConfigureProductReviews(ModelBuilder modelBuilder)
    {
        var reviews = modelBuilder.Entity<ProductReview>();
        reviews.ToTable("ProductReviews", table =>
        {
            table.HasCheckConstraint("CK_ProductReviews_Rating", "[Rating] BETWEEN 1 AND 5");
            table.HasCheckConstraint("CK_ProductReviews_HelpfulCount", "[HelpfulCount] >= 0");
        });
        reviews.HasKey(review => review.ProductReviewId);
        reviews.HasOne<Product>().WithMany().HasForeignKey(review => review.ProductId).OnDelete(DeleteBehavior.Restrict);
        reviews.HasOne(review => review.OrderItem).WithMany().HasForeignKey(review => review.OrderItemId).OnDelete(DeleteBehavior.Restrict);
        reviews.HasOne<CustomerUser>().WithMany().HasForeignKey(review => review.CustomerUserId).OnDelete(DeleteBehavior.Restrict);
        reviews.HasIndex(review => review.OrderItemId).IsUnique();
        reviews.HasIndex(review => new { review.ProductId, review.DeletedAt, review.CreatedAt });
        reviews.HasIndex(review => new { review.ProductId, review.Rating });
        reviews.Property(review => review.ReviewerName).HasMaxLength(100);
        reviews.Property(review => review.VariantNameSnapshot).HasMaxLength(100);
        reviews.Property(review => review.Comment).HasMaxLength(1000);
        reviews.Property(review => review.ImagePaths).HasMaxLength(400);
        reviews.Property(review => review.AdminReply).HasMaxLength(1000);
        reviews.Property(review => review.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");

        var votes = modelBuilder.Entity<ProductReviewVote>();
        votes.HasKey(vote => new { vote.ProductReviewId, vote.CustomerUserId });
        votes.HasOne<ProductReview>().WithMany(review => review.Votes)
            .HasForeignKey(vote => vote.ProductReviewId).OnDelete(DeleteBehavior.Cascade);
        votes.HasOne<CustomerUser>().WithMany().HasForeignKey(vote => vote.CustomerUserId).OnDelete(DeleteBehavior.Restrict);
        votes.Property(vote => vote.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
    }
}
