using System.Net;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Product_review_requires_ownership_and_soft_delete_preserves_the_once_only_rule()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
        var reviews = scope.ServiceProvider.GetRequiredService<ProductReviewService>();

        async Task<CustomerUser> NewCustomer(string name)
        {
            var email = $"qa-{Guid.NewGuid():N}@example.test";
            var user = new CustomerUser { UserName = email, Email = email, DisplayName = name };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            return user;
        }

        var buyer = await NewCustomer("Lê Lan Anh");
        var voter = await NewCustomer("Khách thử");
        var variant = await db.ProductVariants.AsNoTracking().Where(item => item.IsActive && item.Product.IsActive && item.Stock > 5)
            .OrderByDescending(item => item.VariantId).FirstAsync();
        var order = await orders.CreateCodOrderAsync(new CheckoutOrderRequest(Guid.NewGuid(), buyer.DisplayName, "0912345678",
            "Địa chỉ kiểm thử nhận hàng", [new CheckoutOrderLine(variant.VariantId, 1, variant.Price)], CustomerUserId: buyer.Id));
        var itemId = order.Items.Single().OrderItemId;
        const string text = "Mùi nến dịu nhẹ, hợp buổi tối.";
        await Assert.ThrowsAsync<ProductReviewException>(() => reviews.CreateAsync(variant.ProductId, itemId, buyer.Id, 4, text, []));
        await orders.ConfirmAsync(order.OrderId, 0);
        await orders.TransitionAsync(order.OrderId, OrderStatuses.Shipping);
        await orders.TransitionAsync(order.OrderId, OrderStatuses.Completed);
        await Assert.ThrowsAsync<ProductReviewException>(() => reviews.CreateAsync(variant.ProductId, itemId, voter.Id, 4, text, []));

        using var bitmap = new SKBitmap(4, 4);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(encoded.ToArray());
        var image = new FormFile(stream, 0, stream.Length, "images", "candle.png");
        await reviews.CreateAsync(variant.ProductId, itemId, buyer.Id, 4, text, [image]);
        await Assert.ThrowsAsync<ProductReviewException>(() => reviews.CreateAsync(variant.ProductId, itemId, buyer.Id, 5, text, []));

        var page = await reviews.GetPublicAsync(variant.ProductId, buyer.Id, 4, true, "moi-nhat", 1);
        var entry = Assert.Single(page.Reviews, review => review.IsOwn);
        Assert.Equal("L*** Anh", entry.ReviewerName);
        Assert.Null(entry.OrderCode);
        Assert.True(page.HasCompletedPurchase);
        Assert.Empty(page.EligibleItems);
        using var photo = await client.GetAsync(Assert.Single(entry.ImagePaths));
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/webp", photo.Content.Headers.ContentType?.MediaType);

        await Assert.ThrowsAsync<ProductReviewException>(() => reviews.ToggleHelpfulAsync(entry.Id, buyer.Id));
        Assert.Equal(variant.ProductId, await reviews.ToggleHelpfulAsync(entry.Id, voter.Id));
        Assert.Equal(variant.ProductId, await reviews.ToggleHelpfulAsync(entry.Id, voter.Id));
        await reviews.SetReplyAsync(entry.Id, "Cảm ơn bạn đã chia sẻ!");
        var admin = await reviews.GetAdminAsync(variant.ProductId, order.OrderCode, "da", 4, "cu-nhat", 1);
        var moderated = Assert.Single(admin.Reviews);
        Assert.Equal(buyer.DisplayName, moderated.ReviewerName);
        Assert.Equal("Cảm ơn bạn đã chia sẻ!", moderated.AdminReply);
        Assert.Equal(0, moderated.HelpfulCount);
        await reviews.RemoveReplyAsync(entry.Id);
        await reviews.DeleteAsync(entry.Id);
        Assert.Equal(0, (await reviews.GetAdminAsync(variant.ProductId, order.OrderCode, null, null, null, 1)).TotalCount);
        using var removedPhoto = await client.GetAsync(Assert.Single(entry.ImagePaths));
        Assert.Equal(HttpStatusCode.NotFound, removedPhoto.StatusCode);
        await Assert.ThrowsAsync<ProductReviewException>(() => reviews.CreateAsync(variant.ProductId, itemId, buyer.Id, 5, text, []));
    }
}
