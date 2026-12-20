using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Promotions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    private const string PromotionData = "/Admin/Promotions/Data";
    private const string PromotionValidate = "/Admin/Promotions/Validate";
    private static readonly DateTimeOffset PromotionNow =
        new DateTimeOffset(2045, 3, 11, 0, 2, 41, TimeSpan.FromHours(7)).AddTicks(1234567);

    private static WebApplicationFactory<global::Program> PromotionFactory(TimeProvider? clock = null) =>
        CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(clock ?? new FixedClock(PromotionNow))));

    private static PromotionInput UpcomingPromotion(string kind = PromotionKinds.Flash) =>
        new("  Chương trình QA  ", kind, PromotionScopes.AllProducts, 20, null, null,
            PromotionNow.AddMinutes(1), PromotionNow.AddMinutes(16), true, null, null);

    private static async Task<JsonElement> PostPromotionAsync(HttpClient client, string token, string url, object input)
    {
        using var response = await PostWithToken(client, url, token, JsonContent.Create(input));
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task RejectPromotionAsync(HttpClient client, string token, string url,
        object input, string field, string message)
    {
        using var response = await PostWithToken(client, url, token, JsonContent.Create(input));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(message, json.GetProperty("errors").GetProperty(field).GetString());
    }

    [Theory]
    [InlineData(PromotionKinds.Normal)]
    [InlineData(PromotionKinds.Seasonal)]
    [InlineData(PromotionKinds.Flash)]
    public async Task Admin_promotion_schedule_uses_the_instant_and_five_minute_grace_for_every_kind(string kind)
    {
        using var factory = PromotionFactory();
        using var client = factory.CreateClient();
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Promotions"));
        var input = UpcomingPromotion(kind);
        const string startError = "Thời gian bắt đầu phải từ bây giờ trở đi.";
        const string endError = "Thời gian kết thúc phải sau thời gian bắt đầu và sau thời điểm hiện tại.";
        await RejectPromotionAsync(client, token, PromotionData, input with { StartsAt = PromotionNow.AddDays(-1) }, "startsAt", startError);
        await RejectPromotionAsync(client, token, PromotionValidate, input with { StartsAt = PromotionNow.AddMinutes(-5).AddTicks(-1) }, "startsAt", startError);
        await PostPromotionAsync(client, token, PromotionValidate, input with { StartsAt = PromotionNow.AddMinutes(-5) });
        await RejectPromotionAsync(client, token, PromotionValidate, input with { EndsAt = input.StartsAt }, "endsAt", endError);
        await RejectPromotionAsync(client, token, PromotionData, input with { StartsAt = PromotionNow.AddMinutes(-4), EndsAt = PromotionNow }, "endsAt", endError);
        await RejectPromotionAsync(client, token, PromotionValidate, input with { EndsAt = input.EndsAt!.Value.AddTicks(-1) },
            "endsAt", "Chương trình phải kéo dài ít nhất 15 phút.");
        if (kind == PromotionKinds.Normal)
            await PostPromotionAsync(client, token, PromotionValidate, input with { EndsAt = null });
        else
            await RejectPromotionAsync(client, token, PromotionValidate, input with { EndsAt = null }, "endsAt", "Chọn thời điểm kết thúc.");

        var id = (await PostPromotionAsync(client, token, PromotionData, input)).GetProperty("id").GetInt32();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        try
        {
            var saved = await db.Promotions.AsNoTracking().SingleAsync(p => p.PromotionId == id);
            Assert.Equal("Chương trình QA", saved.Name);
            Assert.Equal(input.StartsAt!.Value.UtcDateTime, saved.StartsAt);
            Assert.Equal(input.EndsAt!.Value.UtcDateTime, saved.EndsAt);
            input = input with { RowVersion = Convert.ToBase64String(saved.RowVersion) };
            await RejectPromotionAsync(client, token, PromotionData + "/" + id,
                input with { StartsAt = PromotionNow.AddDays(-1) }, "startsAt", startError);
            if (kind == PromotionKinds.Normal)
            {
                await PostPromotionAsync(client, token, PromotionData + "/" + id, input with { EndsAt = null });
                Assert.Null(await db.Promotions.Where(p => p.PromotionId == id).Select(p => p.EndsAt).SingleAsync());
            }
        }
        finally
        {
            await db.Promotions.Where(p => p.PromotionId == id).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Admin_promotion_reports_catalog_and_selected_variant_errors_on_their_fields()
    {
        using var factory = PromotionFactory();
        using var client = factory.CreateClient();
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Promotions"));
        await using var scope = factory.Services.CreateAsyncScope();
        var variant = await TestCheckoutVariantAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
        var input = UpcomingPromotion();
        var item = new PromotionItemInput(variant.VariantId, variant.Price - 1, null, null);
        var chosen = input with { Scope = PromotionScopes.Selected, Items = [item] };
        var prefix = $"variant.{variant.VariantId}.";
        const string quotaError = "Số suất phải từ 1 trở lên, hoặc để trống nếu không giới hạn.";
        const string customerError = "Mỗi khách tối đa (5) không được lớn hơn số suất (3).";
        foreach (var invalid in new[] { 0m, -1m, 1.5m, (decimal)int.MaxValue + 1 })
        {
            await RejectPromotionAsync(client, token, PromotionValidate, input with { AllProductsQuantityLimit = invalid },
                "allProductsQuantityLimit", quotaError);
            await RejectPromotionAsync(client, token, PromotionData, chosen with { Items = [item with { QuantityLimit = invalid }] },
                prefix + "quantityLimit", quotaError);
        }
        await RejectPromotionAsync(client, token, PromotionValidate,
            input with { AllProductsQuantityLimit = 3, AllProductsPerCustomerLimit = 5 }, "allProductsPerCustomerLimit", customerError);
        await RejectPromotionAsync(client, token, PromotionData,
            chosen with { Items = [item with { QuantityLimit = 3, PerCustomerLimit = 5 }] }, prefix + "perCustomerLimit", customerError);
        foreach (var percent in new[] { 0m, 7.5m, 91m })
            await RejectPromotionAsync(client, token, PromotionData, input with { AllProductsPercent = percent },
                "allProductsPercent", "Mức giảm phải là số nguyên từ 1 đến 90%.");
        await RejectPromotionAsync(client, token, PromotionValidate, chosen with { Items = [] }, "items", "Hãy thêm ít nhất 1 sản phẩm.");
        await RejectPromotionAsync(client, token, PromotionData, input with { Name = "    " }, "name", "Nhập tên chương trình, tối đa 120 ký tự.");
    }

    [Fact]
    public async Task Admin_promotion_keeps_precise_running_starts_and_duplicates_expired_campaigns_as_future_drafts()
    {
        var clock = new CustomerDirectoryClock(PromotionNow);
        using var factory = PromotionFactory(clock);
        using var client = factory.CreateClient();
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Promotions"));
        var input = UpcomingPromotion() with { EndsAt = PromotionNow.AddHours(2), AllProductsQuantityLimit = 5 };
        var id = (await PostPromotionAsync(client, token, PromotionData, input)).GetProperty("id").GetInt32();
        var url = PromotionData + "/" + id;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var copyId = 0;
        try
        {
            clock.Advance(TimeSpan.FromHours(1));
            var detail = await client.GetFromJsonAsync<JsonElement>(url);
            Assert.Equal("running", detail.GetProperty("status").GetString());
            Assert.Equal(input.StartsAt!.Value, detail.GetProperty("startsAt").GetDateTimeOffset());
            input = input with { StartsAt = detail.GetProperty("startsAt").GetDateTimeOffset(), RowVersion = detail.GetProperty("rowVersion").GetString() };
            await RejectPromotionAsync(client, token, PromotionValidate + "?id=" + id,
                input with { StartsAt = input.StartsAt.Value.AddTicks(1) }, "startsAt", "Chương trình đang chạy, không đổi được thời gian bắt đầu.");
            await PostPromotionAsync(client, token, url, input with { AllProductsQuantityLimit = 8 });
            var saved = await db.Promotions.AsNoTracking().SingleAsync(p => p.PromotionId == id);
            Assert.Equal(input.StartsAt.Value.UtcDateTime, saved.StartsAt);
            Assert.Equal(8, saved.AllProductsQuantityLimit);

            async Task<string> Version() => (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("rowVersion").GetString()!;
            foreach (var enable in new[] { false, true, false })
                await PostPromotionAsync(client, token, url + "/Toggle", new PromotionToggle(enable, await Version()));
            clock.Advance(TimeSpan.FromHours(1));
            const string ended = "Chương trình đã kết thúc. Hãy nhân bản để chạy lại.";
            Assert.Equal("ended", (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("status").GetString());
            input = input with { StartsAt = clock.GetUtcNow().AddDays(1), EndsAt = clock.GetUtcNow().AddDays(2), RowVersion = await Version() };
            await RejectPromotionAsync(client, token, PromotionValidate + "?id=" + id, input, "endsAt", ended);
            await RejectPromotionAsync(client, token, url, input, "endsAt", ended);
            await RejectPromotionAsync(client, token, url + "/Toggle", new PromotionToggle(true, input.RowVersion), "endsAt", ended);

            copyId = (await PostPromotionAsync(client, token, url + "/Duplicate", new { })).GetProperty("id").GetInt32();
            var copy = await db.Promotions.AsNoTracking().SingleAsync(p => p.PromotionId == copyId);
            Assert.False(copy.IsActive);
            Assert.True(copy.StartsAt > clock.GetUtcNow().UtcDateTime);
            Assert.Equal(saved.EndsAt - saved.StartsAt, copy.EndsAt - copy.StartsAt);
            Assert.Equal(saved.AllProductsQuantityLimit, copy.AllProductsQuantityLimit);

            // Historical percentage values can still exist in SQL. Starting a draft
            // must apply the same rules as saving the editor.
            await db.Promotions.Where(promotion => promotion.PromotionId == copyId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(promotion => promotion.AllProductsPercent, 12.5m));
            var copyUrl = PromotionData + "/" + copyId;
            var copyDetails = await client.GetFromJsonAsync<JsonElement>(copyUrl);
            await RejectPromotionAsync(client, token, copyUrl + "/Toggle",
                new PromotionToggle(true, copyDetails.GetProperty("rowVersion").GetString()),
                "allProductsPercent", "Mức giảm phải là số nguyên từ 1 đến 90%.");
        }
        finally
        {
            await db.Promotions.Where(p => p.PromotionId == id || p.PromotionId == copyId).ExecuteDeleteAsync();
        }
    }

    [Theory]
    [InlineData(PromotionScopes.AllProducts)]
    [InlineData(PromotionScopes.Selected)]
    public async Task Admin_promotion_unlimited_flash_respects_sold_units_until_expiry_in_both_scopes(string promotionScope)
    {
        var now = DateTimeOffset.UtcNow;
        using var factory = PromotionFactory(new FixedClock(now));
        using var client = factory.CreateClient();
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Promotions"));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var pricing = scope.ServiceProvider.GetRequiredService<IPricingService>();
        var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
        var variant = await TestCheckoutVariantAsync(db);
        var sale = decimal.Floor(variant.Price * .8m);
        var item = new PromotionItemInput(variant.VariantId, sale, null, null);
        var all = promotionScope == PromotionScopes.AllProducts;
        var input = UpcomingPromotion() with
        {
            StartsAt = now.AddMinutes(-1), EndsAt = now.AddMinutes(20),
            Scope = promotionScope, Items = all ? [] : [item]
        };
        var id = (await PostPromotionAsync(client, token, PromotionData, input)).GetProperty("id").GetInt32();
        var url = PromotionData + "/" + id;
        var orderKey = Guid.NewGuid();
        int? orderId = null;
        async Task<JsonElement> ListRow()
        {
            var list = await client.GetFromJsonAsync<JsonElement>(PromotionData + "?kind=flash");
            return list.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("promotionId").GetInt32() == id);
        }
        PromotionInput WithLimit(int? limit) => all ? input with { AllProductsQuantityLimit = limit } :
            input with { Items = [item with { QuantityLimit = limit }] };
        try
        {
            var stored = await db.Promotions.AsNoTracking().Include(p => p.Items).SingleAsync(p => p.PromotionId == id);
            Assert.Null(all ? stored.AllProductsQuantityLimit : Assert.Single(stored.Items).QuantityLimit);
            var order = await orders.CreateOrderAsync(new CheckoutOrderRequest(orderKey, "Khách Flash QA", "0900000042",
                "12 Đội Cấn, Hà Nội", [new CheckoutOrderLine(variant.VariantId, 2, sale)]));
            orderId = order.OrderId;
            Assert.Equal(sale * 2, order.Subtotal);
            var beforeEnd = input.EndsAt!.Value.AddTicks(-1).UtcDateTime;
            var price = (await pricing.GetEffectivePricesAsync([variant.VariantId], beforeEnd, default))[variant.VariantId];
            Assert.Equal(sale, price.Price);
            Assert.Equal(2, price.SoldQuantity);
            Assert.Null(price.RemainingQuantity);
            var quote = await pricing.GetCheckoutQuoteAsync([new(variant.VariantId, 2)], null, "0900000042", beforeEnd, default);
            Assert.Equal(sale * 2, quote.Subtotal);
            Assert.Equal(variant.Price, (await pricing.GetEffectivePricesAsync([variant.VariantId], input.EndsAt.Value.UtcDateTime, default))[variant.VariantId].Price);

            var row = await ListRow();
            Assert.Equal(JsonValueKind.Null, row.GetProperty("quantityLimit").ValueKind);
            Assert.Equal(2, row.GetProperty("soldQuantity").GetInt32());
            var fragment = await client.GetStringAsync("/Home/FeaturedPromotions");
            Assert.Contains($"id=\"lumi-campaign-{id}\"", fragment);
            Assert.DoesNotContain("<progress", fragment);
            var detail = await client.GetFromJsonAsync<JsonElement>(url);
            Assert.True(detail.GetProperty("hasOrders").GetBoolean());
            input = input with { RowVersion = detail.GetProperty("rowVersion").GetString() };
            await RejectPromotionAsync(client, token, url, input with { Kind = PromotionKinds.Seasonal },
                "kind", "Chương trình đã có đơn hàng. Không thể đổi loại chương trình.");
            await RejectPromotionAsync(client, token, url, WithLimit(1),
                all ? "allProductsQuantityLimit" : $"variant.{variant.VariantId}.quantityLimit",
                all ? "Số suất của mỗi biến thể phải bằng hoặc lớn hơn số đã bán." : "Số suất phải bằng hoặc lớn hơn số đã bán.");
            await PostPromotionAsync(client, token, url, WithLimit(3));
            Assert.True((await ListRow()).GetProperty("quantityLimit").GetInt64() >= 3);
            using var stale = await PostWithToken(client, url, token, JsonContent.Create(WithLimit(null)));
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            input = input with { RowVersion = (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("rowVersion").GetString() };
            await PostPromotionAsync(client, token, url, WithLimit(null));
            Assert.Equal(JsonValueKind.Null, (await ListRow()).GetProperty("quantityLimit").ValueKind);
        }
        finally
        {
            if (orderId is int placed) await orders.TransitionAsync(placed, OrderStatuses.Cancelled);
            await db.Orders.Where(order => order.CheckoutRequestId == orderKey).ExecuteDeleteAsync();
            await db.Promotions.Where(p => p.PromotionId == id).ExecuteDeleteAsync();
        }
    }
}
