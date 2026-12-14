using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Order_receipts_separate_guest_proof_from_account_ownership()
    {
        using var factory = CreateDatabaseFactory();
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherBrowser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variant = await db.ProductVariants.AsNoTracking()
            .FirstAsync(row => row.IsActive && row.Stock > 2);
        var phone = $"0{Random.Shared.Next(100_000_000, 999_999_999)}";
        const string privateAddress = "Số nhà riêng dùng để kiểm tra quyền xem";
        const string recipient = "Người nhận LUMI";

        async Task<ProofReceipt> PlaceOrder(HttpClient client)
        {
            var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/Checkout"));
            using var response = await PostWithToken(client, "/Home/Checkout", token, JsonContent.Create(new
            {
                CheckoutRequestId = Guid.NewGuid(),
                RecipientName = recipient,
                Phone = phone,
                ShippingAddress = privateAddress,
                Items = new[] { new CheckoutOrderLine(variant.VariantId, 1, variant.Price) }
            }));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return Assert.IsType<ProofReceipt>(await response.Content.ReadFromJsonAsync<ProofReceipt>());
        }

        var guest = await PlaceOrder(browser);
        Assert.Contains("key=", guest.SuccessUrl);
        var guestPage = WebUtility.HtmlDecode(await browser.GetStringAsync(guest.SuccessUrl));
        Assert.Contains("Muốn xem lại đơn này sau?", guestPage);
        Assert.Contains(phone[..4] + "***" + phone[^3..], guestPage);
        Assert.DoesNotContain(phone, guestPage);
        Assert.DoesNotContain(privateAddress, guestPage);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherBrowser.GetAsync("/Home/OrderSuccess/" + guest.OrderCode)).StatusCode);

        var signupPath = "/Home/SignUp?orderCode=" + guest.OrderCode;
        var otherSignup = await otherBrowser.GetStringAsync(signupPath);
        Assert.DoesNotContain(phone, otherSignup);
        var ownSignup = await browser.GetStringAsync(signupPath);
        Assert.Contains(phone, ownSignup);
        using var signedUp = await PostWithToken(browser, "/Home/SignUp", ReadAntiforgeryToken(ownSignup),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Name"] = recipient, ["Phone"] = phone, ["Email"] = $"receipt-{Guid.NewGuid():N}@example.test",
                ["Password"] = "LumiReceipt123!", ["ConfirmPassword"] = "LumiReceipt123!"
            }));
        Assert.Equal(HttpStatusCode.Redirect, signedUp.StatusCode);
        Assert.Null(await db.Orders.Where(row => row.OrderCode == guest.OrderCode)
            .Select(row => row.CustomerUserId).SingleAsync());

        var owned = await PlaceOrder(browser);
        Assert.DoesNotContain("key=", owned.SuccessUrl);
        var ownerPage = WebUtility.HtmlDecode(await browser.GetStringAsync(owned.SuccessUrl));
        Assert.Contains("Xem đơn trong tài khoản", ownerPage);
        Assert.Contains(privateAddress, ownerPage);
        Assert.Equal(HttpStatusCode.NotFound, (await otherBrowser.GetAsync(owned.SuccessUrl)).StatusCode);

        var orderService = scope.ServiceProvider.GetRequiredService<IOrderService>();
        await orderService.TransitionAsync(guest.OrderId, OrderStatuses.Cancelled);
        await orderService.TransitionAsync(owned.OrderId, OrderStatuses.Cancelled);
    }

    private sealed record ProofReceipt(int OrderId, string OrderCode, string SuccessUrl);
}
