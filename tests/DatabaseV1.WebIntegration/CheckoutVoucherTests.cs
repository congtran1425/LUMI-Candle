using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Checkout;
using LUMI_Candle.Services.Promotions;
using LUMI_Candle.Services.Vouchers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Admin_voucher_api_validates_duplicates_edits_and_version()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Vouchers"));
        var code = "ADMIN-" + Guid.NewGuid().ToString("N")[..12];
        var input = new AdminVoucherInput(code.ToLowerInvariant(), "Mã quản trị", VoucherDiscountTypes.Percent,
            20m, 40_000m, 100_000m, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1),
            12, 1, VoucherAudiences.Loyal, RequiresLogin: false);
        const string url = "/Admin/Vouchers/Data";

        using var invalid = await PostWithToken(client, url, token,
            JsonContent.Create(input with { DiscountValue = 101m }));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var create = await PostWithToken(client, url, token, JsonContent.Create(input));
        create.EnsureSuccessStatusCode();
        var id = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var detail = await client.GetFromJsonAsync<JsonElement>($"{url}/{id}");
        Assert.Equal(code.ToUpperInvariant(), detail.GetProperty("code").GetString());
        Assert.True(detail.GetProperty("requiresLogin").GetBoolean());
        var version = detail.GetProperty("rowVersion").GetString();

        using var duplicateCode = await PostWithToken(client, url, token, JsonContent.Create(input));
        Assert.Equal(HttpStatusCode.BadRequest, duplicateCode.StatusCode);

        using var copy = await PostWithToken(client, $"{url}/{id}/Duplicate", token, JsonContent.Create(new { }));
        copy.EnsureSuccessStatusCode();
        var copyId = (await copy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var copied = await client.GetFromJsonAsync<JsonElement>($"{url}/{copyId}");
        Assert.Equal(code.ToUpperInvariant() + "-COPY", copied.GetProperty("code").GetString());
        Assert.False(copied.GetProperty("isActive").GetBoolean());

        using var changed = await PostWithToken(client, $"{url}/{id}", token,
            JsonContent.Create(input with { Name = "Đổi tên mã", RowVersion = version }));
        changed.EnsureSuccessStatusCode();
        using var stale = await PostWithToken(client, $"{url}/{id}/Toggle", token,
            JsonContent.Create(new { isActive = false, rowVersion = version }));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>($"{url}?q={code}&status=active");
        Assert.Equal(id, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Guest_voucher_picker_uses_catalog_prices_protects_member_codes_and_persists_order()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variant = await TestCheckoutVariantAsync(db);
        var open = TestVoucher("GUEST");
        var member = TestVoucher("ONLY", requiresLogin: true);
        var loyal = TestVoucher("LOYAL", requiresLogin: true);
        loyal.Audience = VoucherAudiences.Loyal;
        var expired = TestVoucher("EXPIRED", requiresLogin: true);
        expired.StartsAt = DateTime.UtcNow.AddDays(-4);
        expired.EndsAt = DateTime.UtcNow.AddDays(-2);
        var minimum = TestVoucher("MIN");
        minimum.MinOrderSubtotal = variant.Price + 25_000m;
        db.Vouchers.AddRange(open, member, loyal, expired, minimum);
        await db.SaveChangesAsync();

        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/Checkout"));
        var items = new[] { new { variantId = variant.VariantId, quantity = 1, price = 1 } };
        using var noToken = await client.PostAsJsonAsync("/Home/Vouchers/Available", new { items });
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        using var available = await PostWithToken(client, "/Home/Vouchers/Available", token, JsonContent.Create(new { items }));
        available.EnsureSuccessStatusCode();
        var offers = await available.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(offers.GetProperty("eligible").EnumerateArray(), item => item.GetProperty("code").GetString() == open.Code);
        Assert.Contains(offers.GetProperty("loginRequired").EnumerateArray(), item => item.GetProperty("code").GetString() == member.Code);
        Assert.Contains(offers.GetProperty("ineligible").EnumerateArray(), item =>
            item.GetProperty("code").GetString() == minimum.Code && item.GetProperty("missingAmount").GetString() == "25000");
        Assert.DoesNotContain(loyal.Code, offers.GetRawText(), StringComparison.Ordinal);

        async Task<JsonElement> Preview(string code, HttpStatusCode status, string? shippingMethodCode = null)
        {
            using var response = await PostWithToken(client, "/Home/Vouchers/Preview", token,
                JsonContent.Create(new { code, items, shippingMethodCode }));
            Assert.Equal(status, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        Assert.Equal("voucher_expired", (await Preview(expired.Code, HttpStatusCode.Conflict)).GetProperty("code").GetString());
        Assert.Equal("voucher_login_required", (await Preview(member.Code, HttpStatusCode.Conflict)).GetProperty("code").GetString());
        var quote = await Preview(open.Code.ToLowerInvariant(), HttpStatusCode.OK, "express");
        Assert.Equal(variant.Price.ToString("0", System.Globalization.CultureInfo.InvariantCulture), quote.GetProperty("subtotal").GetString());
        Assert.Equal("10000", quote.GetProperty("discount").GetString());

        var checkout = CheckoutPayload(Guid.NewGuid(), variant, OrderPaymentMethods.Cod);
        object Payload(string code) => new
        {
            checkout.CheckoutRequestId, checkout.RecipientName, checkout.Phone, checkout.ShippingAddress, checkout.Delivery,
            checkout.ShippingMethodCode, checkout.ExpectedShippingFee, checkout.PaymentMethod, checkout.Items,
            voucherCode = code, expectedVoucherDiscount = "10000", totalAmount = 1
        };
        using var paid = await PostWithToken(client, "/Home/Checkout", token, JsonContent.Create(Payload(open.Code)));
        paid.EnsureSuccessStatusCode();
        var receipt = await paid.Content.ReadFromJsonAsync<JsonElement>();
        var orderId = receipt.GetProperty("orderId").GetInt32();
        Assert.Equal(variant.Price + 40_000m, receipt.GetProperty("totalAmount").GetDecimal());
        var receiptHtml = WebUtility.HtmlDecode(await client.GetStringAsync(receipt.GetProperty("successUrl").GetString()!));
        Assert.Contains("Giảm giá (" + open.Code + ")", receiptHtml, StringComparison.Ordinal);
        Assert.Equal("0912345678", await db.VoucherRedemptions.Where(row => row.OrderId == orderId)
            .Select(row => row.PhoneNormalized).SingleAsync());

        using var replay = await PostWithToken(client, "/Home/Checkout", token, JsonContent.Create(Payload(open.Code)));
        replay.EnsureSuccessStatusCode();
        Assert.Equal(orderId, (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetInt32());
        using var mismatched = await PostWithToken(client, "/Home/Checkout", token, JsonContent.Create(Payload(member.Code)));
        Assert.Equal("checkout_request_conflict", (await mismatched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
        await orders.ConfirmAsync(orderId, 50_000m);
        Assert.Equal(variant.Price + 40_000m,
            await db.Orders.Where(row => row.OrderId == orderId).Select(row => row.TotalAmount).SingleAsync());
        await orders.TransitionAsync(orderId, OrderStatuses.Cancelled);
        Assert.Equal(0, await db.Vouchers.Where(row => row.VoucherId == open.VoucherId).Select(row => row.UsedCount).SingleAsync());
    }

    [Fact]
    public async Task Guest_voucher_preview_and_listing_share_the_ip_limit()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variant = await TestCheckoutVariantAsync(db);
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/Cart"));
        var items = new[] { new { variantId = variant.VariantId, quantity = 1 } };

        for (var request = 0; request < 10; request++)
        {
            var route = request % 2 == 0 ? "Preview" : "Available";
            using var response = await PostWithToken(client, "/Home/Vouchers/" + route, token,
                JsonContent.Create(new { items, code = "NO-SUCH-CODE" }));
            Assert.Equal(request % 2 == 0 ? HttpStatusCode.Conflict : HttpStatusCode.OK, response.StatusCode);
        }

        using var limited = await PostWithToken(client, "/Home/Vouchers/Available", token, JsonContent.Create(new { items }));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task Voucher_checkout_serializes_distinct_orders_and_normalizes_phone_across_account_and_guest()
    {
        using var factory = CreateDatabaseFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variant = await TestCheckoutVariantAsync(db);
        var voucher = TestVoucher("SERIAL");
        var last = TestVoucher("LAST");
        last.UsageLimit = 1;
        db.Vouchers.AddRange(voucher, last);
        await db.SaveChangesAsync();

        var email = $"voucher-{Guid.NewGuid():N}@example.test";
        var user = new CustomerUser { Email = email, UserName = email, DisplayName = "Khách thử voucher" };
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        Assert.True((await userManager.CreateAsync(user)).Succeeded);

        async Task<(Order? Order, string? Error)> Attempt(string code, string phone, string? userId = null)
        {
            await using var context = factory.Services.CreateAsyncScope();
            var orders = context.ServiceProvider.GetRequiredService<IOrderService>();
            try
            {
                var request = TestVoucherOrder(variant.VariantId, code, phone, customerId: userId);
                return (await orders.CreateOrderAsync(request), null);
            }
            catch (VoucherRejectedException error)
            {
                return (null, error.Code);
            }
        }

        var results = await Task.WhenAll(
            Attempt(voucher.Code, "0901 234 567", user.Id),
            Attempt(voucher.Code, "+84901234567"));
        var winner = Assert.Single(results, result => result.Order != null).Order!;
        Assert.Equal("voucher_customer_limit", Assert.Single(results, result => result.Order == null).Error);
        Assert.Equal("0901234567", winner.PhoneNormalized);

        var lastResults = await Task.WhenAll(Attempt(last.Code, "0901678910"), Attempt(last.Code, "0901998910"));
        Assert.Single(lastResults, result => result.Order != null);
        Assert.Equal("voucher_used_up", Assert.Single(lastResults, result => result.Order == null).Error);

        var commands = scope.ServiceProvider.GetRequiredService<IOrderService>();
        await commands.TransitionAsync(winner.OrderId, OrderStatuses.Cancelled);
        await Assert.ThrowsAsync<InvalidOrderTransitionException>(() => commands.TransitionAsync(winner.OrderId, OrderStatuses.Cancelled));
        var next = await Attempt(voucher.Code, "0901234567");
        Assert.NotNull(next.Order);
        Assert.Equal(1, await db.Vouchers.Where(row => row.VoucherId == voucher.VoucherId).Select(row => row.UsedCount).SingleAsync());
    }

    [Fact]
    public async Task ZaloPay_voucher_expiry_does_not_consume_a_real_sale_redemption()
    {
        using var factory = CreateDatabaseFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variant = await TestCheckoutVariantAsync(db);
        var voucher = TestVoucher("FREESHIP");
        voucher.DiscountType = VoucherDiscountTypes.FreeShipping;
        voucher.DiscountValue = 30_000m;
        voucher.UsageLimit = 1;
        db.Vouchers.Add(voucher);
        await db.SaveChangesAsync();

        var service = scope.ServiceProvider.GetRequiredService<IOrderService>();
        var sandbox = await service.CreateOrderAsync(TestVoucherOrder(variant.VariantId, voucher.Code, "0912340000", OrderPaymentMethods.ZaloPay));
        var cod = await service.CreateOrderAsync(TestVoucherOrder(variant.VariantId, voucher.Code, "0912340000"));
        Assert.Equal(variant.Price, sandbox.TotalAmount);
        Assert.Equal(variant.Price, cod.TotalAmount);
        await service.ExpireZaloPayAsync(sandbox.OrderId);
        await service.ExpireZaloPayAsync(sandbox.OrderId);
        Assert.NotNull(await db.VoucherRedemptions.Where(row => row.OrderId == sandbox.OrderId).Select(row => row.ReleasedAt).SingleAsync());
        Assert.Equal(1, await db.Vouchers.Where(row => row.VoucherId == voucher.VoucherId).Select(row => row.UsedCount).SingleAsync());
    }

    [Fact]
    public async Task Voucher_calculates_from_flash_and_regular_lines_before_shipping()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var variant = await TestCheckoutVariantAsync(db);
        var sale = variant.Price - 40_000m;
        var subtotal = variant.Price + sale;
        var discount = decimal.Floor(subtotal / 10m);
        var voucher = TestVoucher("PRICE");
        voucher.DiscountType = VoucherDiscountTypes.Percent;
        voucher.DiscountValue = 10m;
        db.Vouchers.Add(voucher);
        await db.SaveChangesAsync();
        var promotions = services.GetRequiredService<AdminPromotionService>();
        var now = DateTimeOffset.UtcNow;
        var promotionId = await promotions.SaveAsync(null, new PromotionInput("Flash + voucher QA", PromotionKinds.Flash,
            PromotionScopes.Selected, null, null, null, now.AddMinutes(-1), now.AddHours(1), true, null,
            [new PromotionItemInput(variant.VariantId, sale, 1, null)]), default);

        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/Checkout"));
        var items = new[] { new { variantId = variant.VariantId, quantity = 2, expectedUnitPrice = sale } };
        using var preview = await PostWithToken(client, "/Home/Vouchers/Preview", token,
            JsonContent.Create(new { code = voucher.Code, items, shippingMethodCode = "express" }));
        preview.EnsureSuccessStatusCode();
        var quote = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(subtotal, decimal.Parse(quote.GetProperty("subtotal").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(discount, decimal.Parse(quote.GetProperty("discount").GetString()!, System.Globalization.CultureInfo.InvariantCulture));

        var checkout = CheckoutPayload(Guid.NewGuid(), variant, OrderPaymentMethods.Cod);
        using var placed = await PostWithToken(client, "/Home/Checkout", token,
            JsonContent.Create(new
            {
                checkout.CheckoutRequestId, checkout.RecipientName, checkout.Phone, checkout.ShippingAddress,
                checkout.Delivery, checkout.ShippingMethodCode, checkout.ExpectedShippingFee, checkout.PaymentMethod,
                items, voucherCode = voucher.Code, expectedVoucherDiscount = discount, expectedMerchandiseSubtotal = subtotal
            }));
        placed.EnsureSuccessStatusCode();
        var receipt = await placed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(subtotal + 50_000m - discount, receipt.GetProperty("totalAmount").GetDecimal());

        var orderId = receipt.GetProperty("orderId").GetInt32();
        var lines = await db.OrderItems.AsNoTracking().Where(item => item.OrderId == orderId).ToListAsync();
        Assert.Equal(promotionId, Assert.Single(lines, item => item.UnitPrice == sale).PromotionId);
        Assert.Null(Assert.Single(lines, item => item.UnitPrice == variant.Price).PromotionId);

        await services.GetRequiredService<IOrderService>().TransitionAsync(orderId, OrderStatuses.Cancelled);
        await db.Promotions.Where(promotion => promotion.PromotionId == promotionId)
            .ExecuteUpdateAsync(update => update.SetProperty(promotion => promotion.IsActive, false));
    }

    private static Voucher TestVoucher(string prefix, bool requiresLogin = false) => new()
    {
        Code = prefix + "-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
        Name = "Mã kiểm tra",
        DiscountType = VoucherDiscountTypes.Fixed,
        DiscountValue = 10_000m,
        StartsAt = DateTime.UtcNow.AddDays(-1),
        EndsAt = DateTime.UtcNow.AddDays(1),
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow,
        RequiresLogin = requiresLogin,
        IsActive = true
    };

    private static CheckoutOrderRequest TestVoucherOrder(int variantId, string code, string phone,
        string payment = OrderPaymentMethods.Cod, string? customerId = null) => new(Guid.NewGuid(),
        "Khách thử voucher", phone, "Số 12 đường Đội Cấn, Hà Nội", [new CheckoutOrderLine(variantId, 1)],
        CustomerUserId: customerId, Delivery: new CheckoutDelivery("voucher@example.test",
            DeliveryCatalog.ShippingOptions[0], payment, 30_000m), VoucherCode: code);
}
