using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Checkout;
using LUMI_Candle.Services.Promotions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Promotions_preserve_lower_price_allocation_and_cancellation_across_retries()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var pricing = services.GetRequiredService<IPricingService>();
        var admin = services.GetRequiredService<AdminPromotionService>();
        var orders = services.GetRequiredService<IOrderService>();
        var variant = await TestCheckoutVariantAsync(db);
        var now = DateTimeOffset.UtcNow;
        var orderId = Guid.NewGuid();
        var salePrice = variant.Price - 40_000m;
        var fallback = variant.Price - 20_000m;
        var ids = new List<int>();
        try
        {
            var background = new PromotionInput("Ưu đãi nền QA", PromotionKinds.Normal, PromotionScopes.Selected,
                null, null, null, now.AddMinutes(-1), null, true, null,
                [new PromotionItemInput(variant.VariantId, fallback, null, 1)]);
            ids.Add(await admin.SaveAsync(null, background, default));

            var flash = new PromotionInput("Flash QA", PromotionKinds.Flash, PromotionScopes.Selected,
                null, null, null, now.AddMinutes(-1), now.AddMinutes(30), true, null,
                [new PromotionItemInput(variant.VariantId, salePrice, 2, 2)]);
            var conflict = await Assert.ThrowsAsync<PromotionValidationException>(() => admin.SaveAsync(null,
                flash with { Items = [new PromotionItemInput(variant.VariantId, fallback, 2, 2)] }, default));
            Assert.Contains("thấp hơn", conflict.Errors[$"variant.{variant.VariantId}"]);
            ids.Add(await admin.SaveAsync(null, flash, default));
            await Assert.ThrowsAsync<PromotionValidationException>(() => admin.SaveAsync(null, flash, default));

            var page = WebUtility.HtmlDecode(await client.GetStringAsync("/Home/ProductDetail/" + variant.ProductId));
            Assert.Contains("Flash QA", page);
            var adminPage = await client.GetStringAsync("/Admin/Promotions");
            Assert.Contains("promotion-admin", adminPage);
            Assert.Contains("Flash QA", await client.GetStringAsync("/Admin/Promotions/Data?kind=flash"));

            var originalQuote = await pricing.GetCheckoutQuoteAsync([new(variant.VariantId, 4)], null,
                "0912345678", now.UtcDateTime, default);
            Assert.Equal(new[] { 2, 1, 1 }, originalQuote.Lines.Select(line => line.Quantity));
            Assert.Equal(salePrice * 2 + fallback + variant.Price, originalQuote.Subtotal);

            var checkout = new CheckoutOrderRequest(orderId, "Khách QA", "0912345678", "12 Đội Cấn, Hà Nội",
                [new CheckoutOrderLine(variant.VariantId, 4, salePrice)],
                ExpectedMerchandiseSubtotal: originalQuote.Subtotal);
            var persisted = await orders.CreateOrderAsync(checkout);
            Assert.Equal(originalQuote.Subtotal, persisted.Subtotal);
            Assert.Equal(3, persisted.Items.Count);
            Assert.All(persisted.Items, item => Assert.Equal(variant.Price, item.OriginalUnitPrice));
            Assert.Equal(persisted.OrderId, (await orders.CreateOrderAsync(checkout)).OrderId);
            Assert.Equal(variant.Stock - 4, await ReadCheckoutStockAsync(db, variant.VariantId));

            var exhausted = await pricing.GetCheckoutQuoteAsync([new(variant.VariantId, 1)], null,
                "0912345678", now.UtcDateTime, default);
            Assert.Equal(variant.Price, exhausted.Subtotal);
            await orders.TransitionAsync(persisted.OrderId, OrderStatuses.Cancelled);
            Assert.Equal(variant.Stock, await ReadCheckoutStockAsync(db, variant.VariantId));
            Assert.Equal(salePrice, (await pricing.GetCheckoutQuoteAsync([new(variant.VariantId, 1)], null,
                "0912345678", now.UtcDateTime, default)).Subtotal);
        }
        finally
        {
            await db.Orders.Where(order => order.CheckoutRequestId == orderId).ExecuteDeleteAsync();
            await db.Promotions.Where(campaign => ids.Contains(campaign.PromotionId)).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task All_catalog_flash_caps_real_orders_per_variant_and_excludes_sandbox()
    {
        using var factory = CreateDatabaseFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var pricing = services.GetRequiredService<IPricingService>();
        var orders = services.GetRequiredService<IOrderService>();
        var admin = services.GetRequiredService<AdminPromotionService>();
        var variant = await TestCheckoutVariantAsync(db);
        var now = DateTimeOffset.UtcNow;
        var id = await admin.SaveAsync(null, new PromotionInput("Flash toàn bộ QA", PromotionKinds.Flash,
            PromotionScopes.AllProducts, 15m, 1, null, now.AddMinutes(-1), now.AddHours(1), true, null, null), default);
        var sandboxKey = Guid.NewGuid();
        var firstKey = Guid.NewGuid();
        var secondKey = Guid.NewGuid();
        var salePrice = decimal.Floor(variant.Price * 0.85m);
        try
        {
            var sandboxDelivery = new CheckoutDelivery("checkout-test@example.test",
                new ShippingOption("express", "Giao nhanh", 50_000m), OrderPaymentMethods.ZaloPay, 50_000m);
            Assert.Equal(salePrice, (await pricing.GetEffectivePricesAsync([variant.VariantId], now.UtcDateTime, default))[variant.VariantId].Price);
            var sandbox = await orders.CreateOrderAsync(Request(sandboxKey, "0912345678", sandboxDelivery));
            Assert.Equal(salePrice, sandbox.Subtotal);
            Assert.Equal(salePrice, (await pricing.GetEffectivePricesAsync([variant.VariantId], now.UtcDateTime, default))[variant.VariantId].Price);
            Assert.Equal(salePrice, (await pricing.GetCheckoutQuoteAsync([new(variant.VariantId, 1)], null,
                "0912345678", now.UtcDateTime, default)).Subtotal);

            async Task<Order> Buy(Guid key, string phone)
            {
                await using var buyer = factory.Services.CreateAsyncScope();
                return await buyer.ServiceProvider.GetRequiredService<IOrderService>().CreateOrderAsync(Request(key, phone));
            }

            var results = await Task.WhenAll(Buy(firstKey, "0912345678"), Buy(secondKey, "0908765432"));
            Assert.Single(results, order => order.Subtotal == salePrice);
            Assert.Single(results, order => order.Subtotal == variant.Price);
            Assert.Equal(variant.Stock - 2, await ReadCheckoutStockAsync(db, variant.VariantId));
            Assert.Equal(variant.Price, (await pricing.GetEffectivePricesAsync([variant.VariantId], now.UtcDateTime, default))[variant.VariantId].Price);

            foreach (var order in results) await orders.TransitionAsync(order.OrderId, OrderStatuses.Cancelled);
            await orders.ExpireZaloPayAsync(sandbox.OrderId);
            Assert.Equal(variant.Stock, await ReadCheckoutStockAsync(db, variant.VariantId));
        }
        finally
        {
            await db.Orders.Where(order => order.CheckoutRequestId == sandboxKey || order.CheckoutRequestId == firstKey ||
                order.CheckoutRequestId == secondKey).ExecuteDeleteAsync();
            await db.Promotions.Where(campaign => campaign.PromotionId == id).ExecuteDeleteAsync();
        }

        CheckoutOrderRequest Request(Guid key, string phone, CheckoutDelivery? delivery = null) =>
            new(key, "Khách QA", phone, "12 Đội Cấn, Hà Nội", [new CheckoutOrderLine(variant.VariantId, 1)],
                Delivery: delivery);
    }
}
