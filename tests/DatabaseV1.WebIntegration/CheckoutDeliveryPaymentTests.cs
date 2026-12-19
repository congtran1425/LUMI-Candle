using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Checkout;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    private const int TestZaloApp = 123456;
    private const string TestCallbackKey = "local-test-key-for-zalopay-callback";
    private static readonly CheckoutAddressInput TestDelivery = new()
    {
        RecipientName = "Nguyễn An",
        Phone = "+84 912 345 678",
        Email = "checkout-test@example.test",
        ProvinceCode = "01",
        WardCode = "00004",
        AddressLine = "Số 12 đường Đội Cấn"
    };

    [Fact]
    public async Task Checkout_validates_delivery_and_locks_the_selected_shipping_fee()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variant = await TestCheckoutVariantAsync(db);
        var checkoutPage = await client.GetStringAsync("/Home/Checkout");
        Assert.Contains("<script type=\"importmap\">", checkoutPage);
        Assert.Contains("\"/js/customer/storage.js?v=", checkoutPage);
        var token = ReadAntiforgeryToken(checkoutPage);
        var wrongProvince = new
        {
            TestDelivery.RecipientName,
            TestDelivery.Phone,
            TestDelivery.Email,
            ProvinceCode = "79",
            TestDelivery.WardCode,
            TestDelivery.AddressLine
        };
        using var invalid = await PostWithToken(client, "/Home/ValidateCheckoutAddress", token, JsonContent.Create(wrongProvince));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var addressCheck = await PostWithToken(client, "/Home/ValidateCheckoutAddress", token, JsonContent.Create(TestDelivery));
        Assert.Equal(HttpStatusCode.OK, addressCheck.StatusCode);
        var standardized = Assert.IsType<CheckoutAddress>(await addressCheck.Content.ReadFromJsonAsync<CheckoutAddress>());
        Assert.Equal("0912345678", standardized.Phone);
        Assert.Equal("Số 12 đường Đội Cấn, Phường Ba Đình, Thành phố Hà Nội", standardized.ShippingAddress);

        var olderAddress = new
        {
            TestDelivery.RecipientName,
            TestDelivery.Phone,
            TestDelivery.Email,
            TestDelivery.ProvinceCode,
            TestDelivery.WardCode,
            AddressLine = "Số 12",
            Street = "Đội Cấn"
        };
        using var oldCheck = await PostWithToken(client, "/Home/ValidateCheckoutAddress", token, JsonContent.Create(olderAddress));
        Assert.Equal(HttpStatusCode.OK, oldCheck.StatusCode);
        Assert.Equal("Số 12, Đội Cấn, Phường Ba Đình, Thành phố Hà Nội",
            (await oldCheck.Content.ReadFromJsonAsync<CheckoutAddress>())?.ShippingAddress);

        var request = CheckoutPayload(Guid.NewGuid(), variant, OrderPaymentMethods.Cod);
        using var changedFee = await PostWithToken(client, "/Home/Checkout", token, JsonContent.Create(request with { ExpectedShippingFee = 0 }));
        Assert.Equal(HttpStatusCode.Conflict, changedFee.StatusCode);
        Assert.Equal(variant.Stock, await ReadCheckoutStockAsync(db, variant.VariantId));

        using var placed = await PostWithToken(client, "/Home/Checkout", token, JsonContent.Create(request));
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        var receipt = await placed.Content.ReadFromJsonAsync<CheckoutTestReceipt>();
        Assert.NotNull(receipt);
        Assert.Equal(50_000m, receipt.ShippingFee);
        Assert.Equal(variant.Price + 50_000m, receipt.TotalAmount);
        var saved = await db.Orders.AsNoTracking().SingleAsync(order => order.OrderId == receipt.OrderId);
        Assert.Equal(TestDelivery.Email, saved.RecipientEmail);
        Assert.Equal("Giao nhanh", saved.ShippingMethodName);
        Assert.Equal("Số 12 đường Đội Cấn, Phường Ba Đình, Thành phố Hà Nội", saved.ShippingAddress);
        Assert.Null(saved.CustomerUserId);

        var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
        await Assert.ThrowsAsync<InvalidOrderTransitionException>(() => orders.ConfirmAsync(saved.OrderId, 30_000m));
        await orders.ConfirmAsync(saved.OrderId, 50_000m);
        Assert.Equal(OrderStatuses.Processing, await db.Orders.Where(order => order.OrderId == saved.OrderId)
            .Select(order => order.Status).SingleAsync());
        await orders.TransitionAsync(saved.OrderId, OrderStatuses.Cancelled);
        Assert.Equal(variant.Stock, await ReadCheckoutStockAsync(db, variant.VariantId));
    }

    [Fact]
    public async Task ZaloPay_checks_payment_and_expires_without_touching_sales_inventory()
    {
        var gateway = new CheckoutTestGateway();
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ZaloPay:Enabled"] = "true",
                ["ZaloPay:AppId"] = TestZaloApp.ToString(),
                ["ZaloPay:Key1"] = "local-test-key-for-zalopay-create",
                ["ZaloPay:Key2"] = TestCallbackKey,
                ["ZaloPay:CallbackUrl"] = "https://lumi-checkout.test/checkout/zalopay/callback"
            }));
            builder.ConfigureTestServices(services => services.AddHttpClient<ZaloPayGateway>()
                .ConfigurePrimaryHttpMessageHandler(() => gateway));
        });

        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
        var payments = scope.ServiceProvider.GetRequiredService<ZaloPayCheckout>();
        var variant = await TestCheckoutVariantAsync(db);
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/Checkout"));
        var request = CheckoutPayload(Guid.NewGuid(), variant, OrderPaymentMethods.ZaloPay);

        async Task<CheckoutTestReceipt> PlaceAsync(CheckoutTestPayload payload)
        {
            using var response = await PostWithToken(client, "/Home/Checkout", token, JsonContent.Create(payload));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return Assert.IsType<CheckoutTestReceipt>(await response.Content.ReadFromJsonAsync<CheckoutTestReceipt>());
        }

        var receipt = await PlaceAsync(request);
        Assert.Equal(receipt.OrderId, (await PlaceAsync(request)).OrderId);
        Assert.Equal(1, gateway.CreateCalls);
        Assert.Equal(variant.Stock, await ReadCheckoutStockAsync(db, variant.VariantId));
        var payment = Assert.IsType<ZaloPayPayment>(await payments.FindAsync(request.CheckoutRequestId, default));
        Assert.Equal(ZaloPayPaymentStates.Pending, payment.State);
        Assert.Equal("https://sbgateway.zalopay.vn/pay?order=local-test", payment.OrderUrl);
        Assert.NotNull(receipt.PaymentUrl);
        var paymentPage = await client.GetStringAsync(receipt.PaymentUrl);
        Assert.Contains("Thanh toán qua ZaloPay", WebUtility.HtmlDecode(paymentPage));
        Assert.DoesNotContain("Sandbox", paymentPage);
        var qrUrl = "/checkout/zalopay/qr" + new Uri(client.BaseAddress!, receipt.PaymentUrl).Query;
        using var qr = await client.GetAsync(qrUrl);
        Assert.Equal("image/png", qr.Content.Headers.ContentType?.MediaType);

        await Assert.ThrowsAsync<InvalidOrderTransitionException>(() => orders.ConfirmAsync(receipt.OrderId, 50_000m));
        var providerTransactionId = 10_000_000L + receipt.OrderId;
        Assert.Equal(-1, await SendCheckoutCallbackAsync(client, payment.AppTransactionId, (long)receipt.TotalAmount - 1, providerTransactionId));
        Assert.Equal(ZaloPayPaymentStates.Pending, (await payments.FindAsync(request.CheckoutRequestId, default))?.State);
        Assert.Equal(1, await SendCheckoutCallbackAsync(client, payment.AppTransactionId, (long)receipt.TotalAmount, providerTransactionId));
        Assert.Equal(1, await SendCheckoutCallbackAsync(client, payment.AppTransactionId, (long)receipt.TotalAmount, providerTransactionId));
        Assert.Equal(ZaloPayPaymentStates.Paid, (await payments.FindAsync(request.CheckoutRequestId, default))?.State);
        await Assert.ThrowsAsync<InvalidOrderTransitionException>(() => orders.ConfirmAsync(receipt.OrderId, 50_000m));
        await Assert.ThrowsAsync<InvalidOrderTransitionException>(() => orders.TransitionAsync(receipt.OrderId, OrderStatuses.Cancelled));

        var abandonedRequest = request with { CheckoutRequestId = Guid.NewGuid() };
        var abandoned = await PlaceAsync(abandonedRequest);
        var end = DateTime.UtcNow.AddMinutes(-5);
        await db.ZaloPayPayments.Where(row => row.OrderId == abandoned.OrderId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ExpiresAt, end).SetProperty(row => row.NextQueryAt, end));
        await payments.ReconcileDueAsync(default);
        await payments.ReconcileDueAsync(default);
        var expired = Assert.IsType<ZaloPayPayment>(await payments.FindAsync(abandonedRequest.CheckoutRequestId, default));
        Assert.Equal(ZaloPayPaymentStates.Expired, expired.State);
        Assert.Equal(OrderStatuses.Cancelled, expired.Order.Status);
        Assert.Equal(variant.Stock, await ReadCheckoutStockAsync(db, variant.VariantId));

        Assert.Equal(1, await SendCheckoutCallbackAsync(client, expired.AppTransactionId, (long)abandoned.TotalAmount,
            10_000_000L + abandoned.OrderId));
        Assert.Equal(ZaloPayPaymentStates.Review, (await payments.FindAsync(abandonedRequest.CheckoutRequestId, default))?.State);
        Assert.Equal(variant.Stock, await ReadCheckoutStockAsync(db, variant.VariantId));

        var interactiveRequest = request with { CheckoutRequestId = Guid.NewGuid() };
        var interactive = await PlaceAsync(interactiveRequest);
        var interactivePayment = Assert.IsType<ZaloPayPayment>(await payments.FindAsync(interactiveRequest.CheckoutRequestId, default));
        var queryUrl = "/checkout/zalopay/status" + new Uri(client.BaseAddress!, interactive.PaymentUrl!).Query;
        var transactionId = interactivePayment.AppTransactionId;
        var providerId = 10_000_000L + interactive.OrderId;
        Task MakeQueryDueAsync(DateTime due) => db.ZaloPayPayments.Where(row => row.OrderId == interactive.OrderId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.NextQueryAt, due));
        Task<CheckoutPaymentDetails?> ReadStatusAsync() => client.GetFromJsonAsync<CheckoutPaymentDetails>(queryUrl);

        await MakeQueryDueAsync(DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(ZaloPayPaymentStates.Pending, (await ReadStatusAsync())?.State);
        Assert.Equal(0, gateway.QueryCount(transactionId));

        gateway.SetQueryResult(transactionId, (long)interactive.TotalAmount - 1, providerId);
        await MakeQueryDueAsync(DateTime.UtcNow.AddSeconds(-1));
        Assert.Equal(ZaloPayPaymentStates.Pending, (await ReadStatusAsync())?.State);
        Assert.Equal(1, gateway.QueryCount(transactionId));

        gateway.SetQueryResult(transactionId, (long)interactive.TotalAmount, providerId);
        await MakeQueryDueAsync(DateTime.UtcNow.AddSeconds(-1));
        var simultaneous = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ReadStatusAsync()));
        Assert.Contains(simultaneous, status => status?.State == ZaloPayPaymentStates.Paid);
        Assert.Equal(ZaloPayPaymentStates.Paid, (await ReadStatusAsync())?.State);
        Assert.Equal(2, gateway.QueryCount(transactionId));
        Assert.Equal(1, await SendCheckoutCallbackAsync(client, transactionId, (long)interactive.TotalAmount, providerId));
        var paidPage = await client.GetStringAsync(interactive.PaymentUrl);
        Assert.Contains("id=\"payment-waiting\" hidden", paidPage);
        Assert.Contains("Thanh toán thành công", WebUtility.HtmlDecode(paidPage));
        Assert.Contains("Giao dịch này không trừ tiền và đơn hàng không được giao.", WebUtility.HtmlDecode(paidPage));
        Assert.DoesNotContain("Sandbox", paidPage);

        const string oldHistoryNote = "Đơn thử ZaloPay Sandbox, không giữ tồn kho và không giao hàng.";
        await db.OrderStatusHistories.Where(entry => entry.OrderId == interactive.OrderId && entry.OldStatus == null)
            .ExecuteUpdateAsync(update => update.SetProperty(entry => entry.Note, oldHistoryNote));
        var admin = scope.ServiceProvider.GetRequiredService<IAdminOrderQueryService>();
        var detail = Assert.IsType<AdminOrderDetail>(await admin.GetOrderAsync(interactive.OrderId));
        Assert.Equal("Đơn ZaloPay được tạo, không giữ tồn kho và không giao hàng.", Assert.Single(detail.StatusHistory).Note);
    }

    private static CheckoutTestPayload CheckoutPayload(Guid id, ProductVariant variant, string paymentMethod) =>
        new(id, TestDelivery.RecipientName, "0912345678", "Số 12, Đội Cấn, Hà Nội",
            [new CheckoutOrderLine(variant.VariantId, 1, variant.Price)], TestDelivery, "express", 50_000m, paymentMethod);

    private static Task<ProductVariant> TestCheckoutVariantAsync(ApplicationDbContext db) =>
        db.ProductVariants.AsNoTracking().Where(row => row.IsActive && row.Product.IsActive && row.Product.Category.IsActive && row.Stock > 4)
            .OrderByDescending(row => row.VariantId).FirstAsync();

    private static Task<int> ReadCheckoutStockAsync(ApplicationDbContext db, int variantId) =>
        db.ProductVariants.Where(row => row.VariantId == variantId).Select(row => row.Stock).SingleAsync();

    private static async Task<int> SendCheckoutCallbackAsync(HttpClient client, string appTransactionId, long amount, long providerTransactionId)
    {
        var data = JsonSerializer.Serialize(new
        {
            app_id = TestZaloApp,
            app_trans_id = appTransactionId,
            amount,
            zp_trans_id = providerTransactionId
        });
        var mac = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(TestCallbackKey), Encoding.UTF8.GetBytes(data)));
        using var response = await client.PostAsJsonAsync("/checkout/zalopay/callback", new { data, mac, type = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return result.RootElement.GetProperty("return_code").GetInt32();
    }

    private sealed record CheckoutTestPayload(Guid CheckoutRequestId, string RecipientName, string Phone, string ShippingAddress,
        CheckoutOrderLine[] Items, CheckoutAddressInput Delivery, string ShippingMethodCode, decimal ExpectedShippingFee, string PaymentMethod);

    private sealed record CheckoutTestReceipt(int OrderId, decimal ShippingFee, decimal TotalAmount, string? PaymentUrl);

    private sealed class CheckoutTestGateway : HttpMessageHandler
    {
        private int createCalls;
        private readonly ConcurrentDictionary<string, (long Amount, long ProviderId)> queryResults = new();
        private readonly ConcurrentDictionary<string, int> queryCounts = new();
        public int CreateCalls => createCalls;
        public int QueryCount(string transactionId) => queryCounts.GetValueOrDefault(transactionId);
        public void SetQueryResult(string transactionId, long amount, long providerId) =>
            queryResults[transactionId] = (amount, providerId);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath == "/v2/create")
            {
                var form = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                    await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal("zalopayapp", form["bank_code"].ToString());
                Interlocked.Increment(ref createCalls);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { return_code = 1, order_url = "https://sbgateway.zalopay.vn/pay?order=local-test" })
                };
            }
            Assert.Equal("/v2/query", request.RequestUri?.AbsolutePath);
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                await request.Content!.ReadAsStringAsync(cancellationToken));
            var transactionId = query["app_trans_id"].ToString();
            queryCounts.AddOrUpdate(transactionId, 1, (_, count) => count + 1);
            if (queryResults.TryGetValue(transactionId, out var result))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { return_code = 1, amount = result.Amount, zp_trans_id = result.ProviderId })
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { return_code = 2, sub_return_code = -54, is_processing = false })
            };
        }
    }
}
