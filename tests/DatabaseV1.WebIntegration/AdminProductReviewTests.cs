using System.Net;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class AdminAuthorizationTests
{
    [Fact]
    public async Task Admin_moderates_only_the_shop_reply_or_deletes_the_whole_review()
    {
        var unique = Guid.NewGuid().ToString("N");
        var imageKey = Guid.NewGuid();
        var images = Path.Combine(Path.GetTempPath(), $"lumi-review-admin-{unique}");
        Directory.CreateDirectory(images);
        var imageFile = Path.Combine(images, $"{imageKey:N}.webp");
        await File.WriteAllBytesAsync(imageFile, [1, 2, 3]);
        var adminEmail = $"review-admin-{unique}@example.test";
        var customerEmail = $"review-customer-{unique}@example.test";
        const string adminPassword = "ReviewAdmin123";
        const string customerPassword = "ReviewCustomer123";
        var customerText = $"Hương thơm nhẹ, dùng mỗi buổi tối. {unique}";
        const string replyText = "Cảm ơn bạn <b>rất nhiều</b>.";
        var fullName = $"Nguyễn Khách {unique[..8]}";

        try
        {
            using var factory = CreateFactory("Production", requireAuthentication: true).WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ReviewImages:Directory"] = images
                })));
            await using var scope = factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var users = services.GetRequiredService<UserManager<CustomerUser>>();
            var customer = new CustomerUser { Email = customerEmail, UserName = customerEmail, DisplayName = fullName };
            Assert.True((await users.CreateAsync(customer, customerPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(customer, CustomerAccountDefaults.Role)).Succeeded);
            await services.GetRequiredService<AdminAccountProvisioner>().ProvisionAsync(adminEmail, adminPassword);

            var db = services.GetRequiredService<ApplicationDbContext>();
            var variant = await db.ProductVariants.AsNoTracking().Include(item => item.Product)
                .Where(item => item.IsActive && item.Product.IsActive).OrderBy(item => item.VariantId).FirstAsync();
            var productId = variant.ProductId;
            var line = new OrderItem
            {
                VariantId = variant.VariantId, ProductNameSnapshot = variant.Product.Name,
                ProductSKUSnapshot = variant.Product.SKU, VariantNameSnapshot = variant.Name,
                Quantity = 1, UnitPrice = variant.Price, LineTotal = variant.Price
            };
            var order = new Order
            {
                CheckoutRequestId = Guid.NewGuid(), CustomerUserId = customer.Id,
                OrderCode = $"REVIEW-{unique}", RecipientName = fullName,
                Phone = "0900000017", ShippingAddress = "Địa chỉ kiểm thử",
                OrderDate = DateTime.UtcNow, Status = OrderStatuses.Completed,
                Subtotal = variant.Price, ShippingFee = 0, TotalAmount = variant.Price, Items = [line]
            };
            db.Orders.Add(order);
            var review = new ProductReview
            {
                ProductId = productId, OrderItem = line, CustomerUserId = customer.Id,
                ReviewerName = fullName, VariantNameSnapshot = variant.Name, Rating = 2,
                Comment = customerText, ImagePaths = ReviewImageStore.Url(imageKey), CreatedAt = DateTime.UtcNow
            };
            db.ProductReviews.Add(review);
            await db.SaveChangesAsync();

            var adminReview = $"/Admin/Reviews/{review.ProductReviewId}";
            var page = $"/Admin/Products/{productId}?tab=danh-gia";
            var filtered = $"{page}&q={order.OrderCode}&phan-hoi=chua&sao=2";
            var customerPage = $"/Home/ProductDetail/{productId}";
            var options = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true };
            using var anonymous = factory.CreateClient(options);
            using var buyer = factory.CreateClient(options);
            using var admin = factory.CreateClient(options);
            using var buyerLogin = await SignInForProductReviewsAsync(buyer, "/Home/SignIn", customerEmail, customerPassword);
            using var adminLogin = await SignInForProductReviewsAsync(admin, "/Admin/Login", adminEmail, adminPassword);
            Assert.Equal(HttpStatusCode.Redirect, buyerLogin.StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, adminLogin.StatusCode);
            foreach (var route in new[] { $"{adminReview}/Reply", $"{adminReview}/Reply/Delete", $"{adminReview}/Delete" })
            {
                using var deniedAnonymous = await anonymous.PostAsync(route, ReviewForm());
                Assert.Equal(HttpStatusCode.Redirect, deniedAnonymous.StatusCode);
                Assert.Contains("/Admin/Login", deniedAnonymous.Headers.Location!.ToString(), StringComparison.Ordinal);
                using var deniedBuyer = await buyer.PostAsync(route, ReviewForm());
                Assert.Equal(HttpStatusCode.Forbidden, deniedBuyer.StatusCode);
                using var missingToken = await admin.PostAsync(route, ReviewForm());
                Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
            }

            var filteredHtml = await admin.GetStringAsync(filtered);
            Assert.Contains(fullName, WebUtility.HtmlDecode(filteredHtml), StringComparison.Ordinal);
            Assert.Contains(order.OrderCode, filteredHtml, StringComparison.Ordinal);
            Assert.Contains("Chưa phản hồi", WebUtility.HtmlDecode(filteredHtml), StringComparison.Ordinal);
            var empty = WebUtility.HtmlDecode(await admin.GetStringAsync($"{page}&sao=5&q={order.OrderCode}"));
            Assert.Contains("Không tìm thấy đánh giá phù hợp.", empty, StringComparison.Ordinal);
            Assert.DoesNotContain("data-review-row", empty, StringComparison.Ordinal);
            var token = ReadAntiforgeryToken(filteredHtml);

            using var reply = await PostWithToken(admin, $"{adminReview}/Reply", token, ReviewForm(replyText, "https://example.test"));
            Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
            Assert.Equal($"{page}#danh-gia", reply.Headers.Location!.ToString());
            var saved = await db.ProductReviews.AsNoTracking().SingleAsync(item => item.ProductReviewId == review.ProductReviewId);
            Assert.Equal(replyText, saved.AdminReply);
            Assert.NotNull(saved.AdminRepliedAt);
            Assert.Equal(customerText, saved.Comment);
            Assert.Equal((byte)2, saved.Rating);
            var publicHtml = await buyer.GetStringAsync(customerPage);
            Assert.Contains(WebUtility.HtmlEncode("<b>"), publicHtml, StringComparison.Ordinal);
            Assert.DoesNotContain(replyText, publicHtml, StringComparison.Ordinal);

            const string change = "Mình đã ghi nhận góp ý và đã cập nhật phản hồi.";
            using var edit = await PostWithToken(admin, $"{adminReview}/Reply", token, ReviewForm(change, $"{page}&sao=2#danh-gia"));
            Assert.Equal($"{page}&sao=2#danh-gia", edit.Headers.Location!.ToString());
            Assert.Contains(change, WebUtility.HtmlDecode(await buyer.GetStringAsync(customerPage)), StringComparison.Ordinal);
            using var remove = await PostWithToken(admin, $"{adminReview}/Reply/Delete", token, ReviewForm());
            Assert.Equal(HttpStatusCode.Redirect, remove.StatusCode);
            var removed = await db.ProductReviews.AsNoTracking().SingleAsync(item => item.ProductReviewId == review.ProductReviewId);
            Assert.Null(removed.AdminReply);
            Assert.Null(removed.AdminRepliedAt);
            Assert.DoesNotContain(change, WebUtility.HtmlDecode(await buyer.GetStringAsync(customerPage)), StringComparison.Ordinal);

            using var deleted = await PostWithToken(admin, $"{adminReview}/Delete", token, ReviewForm());
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
            var softDeleted = await db.ProductReviews.AsNoTracking().SingleAsync(item => item.ProductReviewId == review.ProductReviewId);
            Assert.NotNull(softDeleted.DeletedAt);
            Assert.Null(softDeleted.ImagePaths);
            Assert.False(File.Exists(imageFile));
            Assert.DoesNotContain(customerText, WebUtility.HtmlDecode(await buyer.GetStringAsync(customerPage)), StringComparison.Ordinal);
            using var missing = await PostWithToken(admin, $"{adminReview}/Reply", token, ReviewForm());
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

            FormUrlEncodedContent ReviewForm(string? text = null, string? returnUrl = null) =>
                new(new Dictionary<string, string>
                {
                    ["reply"] = text ?? string.Empty,
                    ["returnUrl"] = returnUrl ?? string.Empty,
                    ["productId"] = productId.ToString()
                });
        }
        finally
        {
            File.Delete(imageFile);
            Directory.Delete(images);
        }
    }

    private static async Task<HttpResponseMessage> SignInForProductReviewsAsync(
        HttpClient client, string url, string email, string password)
    {
        var token = ReadAntiforgeryToken(await client.GetStringAsync(url));
        return await PostWithToken(client, url, token, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password
        }));
    }
}
