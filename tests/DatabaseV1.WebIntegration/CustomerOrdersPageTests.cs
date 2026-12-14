using System.Net;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Checkout;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Customer_order_pages_enforce_ownership_filter_status_and_allow_only_pending_cancellation()
    {
        using var factory = CreateDatabaseFactory();
        using var buyerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        const string password = "TestingOrder123";
        const string number = "0900000089";
        const string privateNote = "Thông tin nội bộ không được gửi cho khách.";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var commands = scope.ServiceProvider.GetRequiredService<IOrderService>();
        var queries = scope.ServiceProvider.GetRequiredService<CustomerOrderQueryService>();

        async Task<CustomerUser> SignInAsync(HttpClient client, string name)
        {
            var email = $"history-{Guid.NewGuid():N}@example.com";
            var user = new CustomerUser { UserName = email, Email = email, DisplayName = name };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, CustomerAccountDefaults.Role)).Succeeded);

            var signIn = ReadAntiforgeryToken(await client.GetStringAsync("/Home/SignIn"));
            using var response = await PostWithToken(client, "/Home/SignIn", signIn,
                new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = email, ["Password"] = password }));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            return user;
        }

        using var anonymous = await buyerClient.GetAsync("/Home/Orders");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);

        var buyer = await SignInAsync(buyerClient, "Khách có đơn");
        var anotherBuyer = await SignInAsync(otherClient, "Khách khác");
        var variant = new ProductVariant
        {
            Name = "Hũ 150g",
            Price = 189_000m,
            Stock = 20,
            Product = new Product
            {
                Name = "Nến Mộc Đặt Hàng",
                SKU = $"HISTORY-{Guid.NewGuid():N}",
                CategoryId = 1,
                ScentGroupId = 1
            }
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();

        Task<Order> PlaceAsync(string? userId, CheckoutDelivery? delivery = null) =>
            commands.CreateOrderAsync(new CheckoutOrderRequest(Guid.NewGuid(), "Khách nhận hàng", number,
                "Số 12 đường Đội Cấn, Hà Nội", [new CheckoutOrderLine(variant.VariantId, 1)],
                CustomerUserId: userId, Delivery: delivery));

        var pending = await PlaceAsync(buyer.Id);
        var processing = await PlaceAsync(buyer.Id);
        var other = await PlaceAsync(anotherBuyer.Id);
        var guest = await PlaceAsync(null);
        var zaloPay = await PlaceAsync(buyer.Id, new CheckoutDelivery("buyer@example.com",
            new ShippingOption("standard", "Giao tiêu chuẩn", 30_000), OrderPaymentMethods.ZaloPay, 30_000));
        await commands.ConfirmAsync(processing.OrderId, 30_000, privateNote);

        var accountPage = WebUtility.HtmlDecode(await buyerClient.GetStringAsync("/Home/Account"));
        Assert.Contains(buyer.DisplayName, accountPage);
        Assert.Contains(processing.OrderCode, accountPage);

        var list = await buyerClient.GetStringAsync("/Home/Orders");
        Assert.Contains(pending.OrderCode, list);
        Assert.Contains(processing.OrderCode, list);
        Assert.DoesNotContain(other.OrderCode, list);
        Assert.DoesNotContain(guest.OrderCode, list);
        Assert.DoesNotContain(zaloPay.OrderCode, list);

        var filtered = await buyerClient.GetStringAsync("/Home/Orders?status=processing&q=nen%20moc");
        Assert.Contains(processing.OrderCode, filtered);
        Assert.DoesNotContain(pending.OrderCode, filtered);

        using var otherDetail = await buyerClient.GetAsync($"/Home/OrderDetail/{other.OrderCode}");
        using var guestDetail = await buyerClient.GetAsync($"/Home/OrderDetail/{guest.OrderCode}");
        using var sandboxDetail = await buyerClient.GetAsync($"/Home/OrderDetail/{zaloPay.OrderCode}");
        Assert.Equal(HttpStatusCode.NotFound, otherDetail.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, guestDetail.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, sandboxDetail.StatusCode);

        var detail = WebUtility.HtmlDecode(await buyerClient.GetStringAsync($"/Home/OrderDetail/{processing.OrderCode}"));
        Assert.Contains(OrderStatuses.Label(OrderStatuses.Processing), detail);
        Assert.Contains("LUMI đã xác nhận đơn", detail);
        Assert.DoesNotContain(privateNote, detail);

        var cancelUrl = $"/Home/CancelOrder/{pending.OrderCode}";
        using var missingToken = await buyerClient.PostAsync(cancelUrl, null);
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        var buyerToken = ReadAntiforgeryToken(list);
        var otherToken = ReadAntiforgeryToken(await otherClient.GetStringAsync("/Home/Orders"));
        using var wrongBuyer = await PostWithToken(otherClient, cancelUrl, otherToken);
        Assert.Equal(HttpStatusCode.NotFound, wrongBuyer.StatusCode);

        var stock = await db.ProductVariants.Where(row => row.VariantId == variant.VariantId).Select(row => row.Stock).SingleAsync();
        using var cancelled = await PostWithToken(buyerClient, cancelUrl, buyerToken);
        Assert.Equal(HttpStatusCode.Redirect, cancelled.StatusCode);
        var cancelledDetail = WebUtility.HtmlDecode(await buyerClient.GetStringAsync($"/Home/OrderDetail/{pending.OrderCode}"));
        Assert.Contains("Bạn đã hủy đơn.", cancelledDetail);
        Assert.Equal(stock + 1, await db.ProductVariants.Where(row => row.VariantId == variant.VariantId)
            .Select(row => row.Stock).SingleAsync());

        using var processed = await PostWithToken(buyerClient, $"/Home/CancelOrder/{processing.OrderCode}", buyerToken);
        Assert.Equal(HttpStatusCode.Redirect, processed.StatusCode);
        Assert.Equal(OrderStatuses.Processing,
            await db.Orders.Where(row => row.OrderId == processing.OrderId).Select(row => row.Status).SingleAsync());
        Assert.Equal(stock + 1, await db.ProductVariants.Where(row => row.VariantId == variant.VariantId)
            .Select(row => row.Stock).SingleAsync());

        Assert.Null(await queries.GetReceiptAsync(pending.OrderCode, anotherBuyer.Id, pending.CheckoutRequestId));
        Assert.Null(await queries.GetReceiptAsync(guest.OrderCode, buyer.Id, null));
        Assert.Null(await queries.GetReceiptAsync(guest.OrderCode, null, Guid.NewGuid()));
        var receipt = Assert.IsType<LUMI_Candle.Models.CustomerOrderReceipt>(
            await queries.GetReceiptAsync(guest.OrderCode, null, guest.CheckoutRequestId));
        Assert.Equal("0900***089", receipt.Phone);
        Assert.Null(receipt.ShippingAddress);
        Assert.False(receipt.IsOwned);
        var ownedReceipt = await queries.GetReceiptAsync(processing.OrderCode, buyer.Id, null);
        Assert.NotNull(ownedReceipt);
        Assert.True(ownedReceipt.IsOwned);
        Assert.Equal(processing.ShippingAddress, ownedReceipt.ShippingAddress);
        Assert.Null(await queries.GetReceiptAsync(zaloPay.OrderCode, buyer.Id, zaloPay.CheckoutRequestId));
    }

    [Fact]
    public async Task Customer_order_status_labels_match_admin_orders()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        var adminLabels = await client.GetStringAsync("/js/admin/ui.js");
        Assert.Equal(5, OrderStatuses.All.Count);
        foreach (var status in OrderStatuses.All)
            Assert.Contains($"{status}: '{OrderStatuses.Label(status)}'", adminLabels);
    }
}
