using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Promotions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Reorder_combines_promotion_lines_checks_current_availability_and_respects_review_ownership()
    {
        using var factory = CreateDatabaseFactory();
        using var buyerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
        var query = scope.ServiceProvider.GetRequiredService<CustomerOrderQueryService>();
        var promotions = scope.ServiceProvider.GetRequiredService<AdminPromotionService>();
        var reviews = scope.ServiceProvider.GetRequiredService<ProductReviewService>();
        var buyer = await SignInWishlistTestCustomerAsync(users, buyerClient, "Khách mua lại");
        var other = await SignInWishlistTestCustomerAsync(users, otherClient, "Khách khác");
        var first = NewWishlistTestProduct("Nến mua lại");
        var second = NewWishlistTestProduct("Nến hết hàng");
        var third = NewWishlistTestProduct("Nến ngừng bán");
        db.Products.AddRange(first, second, third);
        await db.SaveChangesAsync();
        var firstId = first.Variants.Single().VariantId;
        var secondId = second.Variants.Single().VariantId;
        var thirdId = third.Variants.Single().VariantId;
        var now = DateTimeOffset.UtcNow;
        var flashId = await promotions.SaveAsync(null, new PromotionInput("Flash mua lại QA", PromotionKinds.Flash,
            PromotionScopes.Selected, null, null, null, now.AddMinutes(-1), now.AddMinutes(45), true, null,
            [new PromotionItemInput(firstId, 120_000m, 1, 1)]), default);
        int? currentPromotionId = null;

        Task<Order> Buy(params CheckoutOrderLine[] lines) => orders.CreateCodOrderAsync(new CheckoutOrderRequest(
            Guid.NewGuid(), buyer.DisplayName, "0912345678", "Địa chỉ kiểm thử mua lại", lines, CustomerUserId: buyer.Id));

        try
        {
            var completed = await Buy(new CheckoutOrderLine(firstId, 3), new CheckoutOrderLine(secondId, 1), new CheckoutOrderLine(thirdId, 1));
            Assert.Equal(2, completed.Items.Count(item => item.VariantId == firstId));
            await orders.ConfirmAsync(completed.OrderId, 0);
            await orders.TransitionAsync(completed.OrderId, OrderStatuses.Shipping);
            await orders.TransitionAsync(completed.OrderId, OrderStatuses.Completed);
            var pending = await Buy(new CheckoutOrderLine(firstId, 1));
            var cancelled = await Buy(new CheckoutOrderLine(firstId, 1));
            await orders.CancelCustomerOrderAsync(buyer.Id, cancelled.OrderCode);
            await db.Promotions.Where(row => row.PromotionId == flashId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsActive, false));

            db.ChangeTracker.Clear();
            var available = await db.ProductVariants.SingleAsync(variant => variant.VariantId == firstId);
            available.Stock = 2;
            available.Price = 230_000m;
            var soldOut = await db.ProductVariants.SingleAsync(variant => variant.VariantId == secondId);
            soldOut.Stock = 0;
            var inactive = await db.ProductVariants.SingleAsync(variant => variant.VariantId == thirdId);
            inactive.IsActive = false;
            await db.SaveChangesAsync();

            currentPromotionId = await promotions.SaveAsync(null, new PromotionInput("Giá hiện tại QA", PromotionKinds.Normal,
                PromotionScopes.Selected, null, null, null, DateTimeOffset.UtcNow.AddMinutes(-1), null, true, null,
                [new PromotionItemInput(firstId, 160_000m, null, null)]), default);

            var token = ReadAntiforgeryToken(await buyerClient.GetStringAsync("/Home/Orders"));
            var otherToken = ReadAntiforgeryToken(await otherClient.GetStringAsync("/Home/Orders"));
            var url = $"/Home/Reorder/{completed.OrderCode}";
            using var browserForm = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
            using var fallback = await buyerClient.PostAsync(url, browserForm);
            Assert.Equal(HttpStatusCode.Redirect, fallback.StatusCode);
            Assert.Equal("/Home/Orders", fallback.Headers.Location?.OriginalString);
            var fallbackPage = WebUtility.HtmlDecode(await buyerClient.GetStringAsync(fallback.Headers.Location));
            Assert.Contains("Chưa thêm sản phẩm vào giỏ", fallbackPage);
            using var missingToken = await buyerClient.PostAsync(url, null);
            Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
            using var wrongOwner = await PostWithToken(otherClient, url, otherToken);
            Assert.Equal(HttpStatusCode.NotFound, wrongOwner.StatusCode);
            using var inProgress = await PostWithToken(buyerClient, $"/Home/Reorder/{pending.OrderCode}", token);
            Assert.Equal(HttpStatusCode.Conflict, inProgress.StatusCode);
            await orders.ConfirmAsync(pending.OrderId, 0);
            await orders.TransitionAsync(pending.OrderId, OrderStatuses.Shipping);
            using var shipping = await PostWithToken(buyerClient, $"/Home/Reorder/{pending.OrderCode}", token);
            Assert.Equal(HttpStatusCode.Conflict, shipping.StatusCode);

            using var reorder = await PostWithToken(buyerClient, url, token);
            reorder.EnsureSuccessStatusCode();
            var result = (await reorder.Content.ReadFromJsonAsync<ReorderResult>())!;
            var row = Assert.Single(result.Added);
            Assert.Equal(firstId, row.VariantId);
            Assert.Equal(2, row.Quantity);
            Assert.Equal(2, row.Stock);
            Assert.Equal("160000", row.Price);
            Assert.Equal(3, result.Skipped.Count);
            Assert.Contains(result.Skipped, line => line.Name == first.Name && line.Quantity == 1 && line.Reason.Contains("2"));
            Assert.Contains(result.Skipped, line => line.Name == second.Name && line.Reason == "Hết hàng");
            Assert.Contains(result.Skipped, line => line.Name == third.Name && line.Reason == "Ngừng bán");

            using var buyCancelled = await PostWithToken(buyerClient, $"/Home/Reorder/{cancelled.OrderCode}", token);
            buyCancelled.EnsureSuccessStatusCode();
            Assert.Equal(1, Assert.Single((await buyCancelled.Content.ReadFromJsonAsync<ReorderResult>())!.Added).Quantity);

            var detail = (await query.GetDetailAsync(buyer.Id, completed.OrderCode))!;
            Assert.True(detail.Order.CanReorder);
            Assert.True(detail.Order.CanReview);
            Assert.Null(detail.Order.ReviewTarget);
            Assert.Equal(3, detail.Order.Items.Count(item => item.CanReview));
            var html = WebUtility.HtmlDecode(await buyerClient.GetStringAsync($"/Home/OrderDetail/{completed.OrderCode}"));
            Assert.Contains("Hiện đang hết hàng", html);
            Assert.Contains("Hiện đã ngừng bán", html);
            foreach (var line in detail.Order.Items.Where(item => item.CanReview))
                Assert.Contains($"reviewItem={line.OrderItemId}", html);

            var eligible = detail.Order.Items.Where(item => item.CanReview).ToArray();
            foreach (var line in eligible[..^1])
                await reviews.CreateAsync(line.ProductId, line.OrderItemId, buyer.Id, 5, "Hương nến rất thơm và dễ chịu.", []);
            var remaining = (await query.GetDetailAsync(buyer.Id, completed.OrderCode))!.Order.ReviewTarget;
            Assert.Equal(eligible[^1].OrderItemId, remaining!.OrderItemId);
            var orderHtml = WebUtility.HtmlDecode(await buyerClient.GetStringAsync("/Home/Orders"));
            Assert.Contains($"reviewItem={remaining.OrderItemId}", orderHtml);
            await reviews.CreateAsync(remaining.ProductId, remaining.OrderItemId, buyer.Id, 5, "Hương nến rất thơm và dễ chịu.", []);

            var itemId = eligible[0].OrderItemId;
            var deletedReviewId = await db.ProductReviews.Where(review => review.OrderItemId == itemId)
                .Select(review => review.ProductReviewId).SingleAsync();
            await reviews.DeleteAsync(deletedReviewId);
            var reviewed = (await query.GetDetailAsync(buyer.Id, completed.OrderCode))!;
            Assert.False(reviewed.Order.CanReview);
            Assert.All(reviewed.Order.Items, item => Assert.False(item.CanReview));
        }
        finally
        {
            await db.Promotions.Where(row => row.PromotionId == flashId || row.PromotionId == currentPromotionId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsActive, false));
        }
    }
}
