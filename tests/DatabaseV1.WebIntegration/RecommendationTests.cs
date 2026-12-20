using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services.Catalog;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Recommendations_and_bestsellers_use_completed_orders_distinct_purchases_and_live_catalog()
    {
        var now = new DateTimeOffset(2048, 5, 15, 12, 0, 0, TimeSpan.Zero);
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedClock(now))));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var hiddenCategory = new Category
        {
            Name = "Ẩn gợi ý " + suffix, IsActive = false, CreatedAt = now.UtcDateTime
        };
        db.Categories.Add(hiddenCategory);
        await db.SaveChangesAsync();

        Product MakeProduct(string name, int scentGroup, int category = 1, bool active = true, int stock = 30,
            decimal price = 160000m)
        {
            return new Product
            {
                SKU = "REC-" + name + "-" + suffix, Name = "Gợi ý " + name + " " + suffix,
                CategoryId = category, ScentGroupId = scentGroup, IsActive = active, CreatedAt = now.UtcDateTime,
                Variants =
                [
                    new ProductVariant
                    {
                        Name = "150g - Bấc cotton", Price = price, Stock = stock, IsActive = true,
                        CreatedAt = now.UtcDateTime, IsCover = true,
                        ImagePath = "/images/products/defaults/CANDLE-LAV-001.png"
                    }
                ]
            };
        }

        var a = MakeProduct("A", 1, price: 189000m);
        var b = MakeProduct("B", 2);
        b.Variants.Add(new ProductVariant
        {
            Name = "250g - Bấc gỗ", Price = 210000m, Stock = 30, IsActive = true,
            CreatedAt = now.UtcDateTime, ImagePath = "/images/products/defaults/CANDLE-LAV-001.png"
        });
        var c = MakeProduct("C", 1, price: 135000m);
        var gift = MakeProduct("Gift", 3, category: 2, price: 399000m);
        gift.Variants.Add(new ProductVariant
        {
            Name = "Hộp quà thứ hai", Price = 399000m, Stock = 30, IsActive = true,
            CreatedAt = now.UtcDateTime, ImagePath = "/images/products/defaults/CANDLE-LAV-001.png"
        });
        var stopped = MakeProduct("Stopped", 2, active: false);
        var hidden = MakeProduct("Hidden", 2, category: hiddenCategory.CategoryId);
        var soldOut = MakeProduct("SoldOut", 3, stock: 0);
        var products = new[] { a, b, c, gift, stopped, hidden, soldOut };
        db.Products.AddRange(products);
        await db.SaveChangesAsync();
        var a1 = a.Variants.Single();
        var b1 = b.Variants.First(variant => variant.IsCover);
        var b2 = b.Variants.First(variant => !variant.IsCover);

        Order MakeOrder(int age, string status, string method, params (ProductVariant Variant, int Quantity)[] items)
        {
            var order = new Order
            {
                OrderCode = "REC-" + Guid.NewGuid().ToString("N"),
                CheckoutRequestId = Guid.NewGuid(), RecipientName = "Xuất kiểm thử",
                Phone = "0900000007", ShippingAddress = "Địa chỉ kiểm thử",
                RecipientEmail = "recommendation@example.test", PaymentMethod = method,
                ShippingMethodCode = "standard", ShippingMethodName = "Giao tiêu chuẩn",
                OrderDate = now.UtcDateTime.AddDays(-age), Status = status, ShippingFee = 0
            };
            foreach (var (variant, quantity) in items)
            {
                var amount = variant.Price * quantity;
                order.Items.Add(new OrderItem
                {
                    VariantId = variant.VariantId, ProductNameSnapshot = variant.Product.Name,
                    ProductSKUSnapshot = variant.Product.SKU, VariantNameSnapshot = variant.Name,
                    UnitPrice = variant.Price, Quantity = quantity, LineTotal = amount
                });
            }
            order.Subtotal = order.Items.Sum(item => item.LineTotal);
            order.TotalAmount = order.Subtotal;
            return order;
        }

        var orders = new[]
        {
            MakeOrder(1, OrderStatuses.Completed, OrderPaymentMethods.Cod, (a1, 1), (b1, 1), (b1, 1)),
            MakeOrder(2, OrderStatuses.Completed, OrderPaymentMethods.Cod, (a1, 1), (b1, 1), (b2, 2)),
            MakeOrder(70, OrderStatuses.Completed, OrderPaymentMethods.Cod, (a1, 1), (b2, 3)),
            MakeOrder(3, OrderStatuses.Completed, OrderPaymentMethods.Cod, (a1, 1), (c.Variants.Single(), 1)),
            // Two appearances in the same order are still only one purchase together.
            MakeOrder(4, OrderStatuses.Completed, OrderPaymentMethods.Cod, (a1, 1), (gift.Variants.First(), 1), (gift.Variants.Last(), 1)),
            MakeOrder(5, OrderStatuses.Cancelled, OrderPaymentMethods.Cod, (a1, 100), (c.Variants.Single(), 100)),
            MakeOrder(6, OrderStatuses.Pending, OrderPaymentMethods.Cod, (a1, 100), (c.Variants.Single(), 100)),
            MakeOrder(7, OrderStatuses.Completed, OrderPaymentMethods.ZaloPay, (a1, 100), (c.Variants.Single(), 100)),
            MakeOrder(181, OrderStatuses.Completed, OrderPaymentMethods.Cod, (a1, 100), (c.Variants.Single(), 100)),
            MakeOrder(8, OrderStatuses.Completed, OrderPaymentMethods.Cod, (stopped.Variants.Single(), 20),
                (hidden.Variants.Single(), 20), (soldOut.Variants.Single(), 20))
        };
        var promotion = new Promotion
        {
            Name = "REC-" + suffix, Kind = PromotionKinds.Normal, Scope = PromotionScopes.Selected,
            IsActive = true, StartsAt = now.UtcDateTime.AddDays(-1), EndsAt = now.UtcDateTime.AddDays(1),
            CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime,
            Items = [new PromotionItem { VariantId = b1.VariantId, SalePrice = 120000m }]
        };
        db.Promotions.Add(promotion);
        await db.SaveChangesAsync();
        // One variant can have a promotional allocation and a normal-price
        // allocation in the same order. They must count as one order together.
        var promotionalLine = orders[0].Items.First(line => line.VariantId == b1.VariantId);
        promotionalLine.PromotionId = promotion.PromotionId;
        promotionalLine.PromotionNameSnapshot = promotion.Name;
        promotionalLine.OriginalUnitPrice = b1.Price;
        promotionalLine.UnitPrice = 120000m;
        promotionalLine.LineTotal = promotionalLine.Quantity * promotionalLine.UnitPrice;
        orders[0].Subtotal = orders[0].Items.Sum(line => line.LineTotal);
        orders[0].TotalAmount = orders[0].Subtotal;
        db.Orders.AddRange(orders);

        try
        {
            await db.SaveChangesAsync();
            var ranking = scope.ServiceProvider.GetRequiredService<BestSellerService>();
            var top = await ranking.GetTopAsync(30, 5, default);
            Assert.Equal(b.ProductId, top[0].ProductId);
            Assert.Equal(5L, top[0].SoldQuantity);
            Assert.Equal(4L, top.Single(item => item.ProductId == a.ProductId).SoldQuantity);
            Assert.DoesNotContain(top, item => new[] { stopped.ProductId, hidden.ProductId, soldOut.ProductId }.Contains(item.ProductId));

            var service = scope.ServiceProvider.GetRequiredService<RecommendationService>();
            var suggestions = await service.GetProductRecommendationsAsync(a.ProductId, default);
            Assert.True(suggestions.BoughtTogether.BasedOnOrders);
            var first = suggestions.BoughtTogether.Products[0];
            Assert.Equal(b.ProductId, first.Product.Id);
            Assert.Equal("bought_together", first.ReasonCode);
            Assert.Equal(b1.VariantId, first.DefaultVariant.Id);
            Assert.Equal(120000m, first.StartingVariant.Price);
            Assert.Equal(160000m, first.StartingVariant.OriginalPrice);
            Assert.DoesNotContain(suggestions.BoughtTogether.Products, item =>
                (item.Product.Id == c.ProductId || item.Product.Id == gift.ProductId) && item.ReasonCode == "bought_together");
            Assert.DoesNotContain(suggestions.Related, item => item.Product.Id == a.ProductId ||
                item.Product.Id == b.ProductId || item.Product.Id == stopped.ProductId ||
                item.Product.Id == hidden.ProductId || item.Product.Id == soldOut.ProductId);
            Assert.NotEmpty(suggestions.Related);
            Assert.Equal("same_scent", suggestions.Related[0].ReasonCode);

            var cart = await service.GetCartSuggestionsAsync([a1.VariantId, int.MaxValue, a1.VariantId], 4, default);
            Assert.Equal(4, cart.Count);
            Assert.Equal(b.ProductId, cart[0].Product.Id);
            Assert.DoesNotContain(cart, item => item.Product.Id == a.ProductId);
            Assert.Equal(cart.Count, cart.Select(item => item.Product.Id).Distinct().Count());
            var fallback = await service.GetCartSuggestionsAsync([], 4, default);
            Assert.Equal(b.ProductId, fallback[0].Product.Id);

            var productPage = WebUtility.HtmlDecode(await client.GetStringAsync($"/Home/ProductDetail/{a.ProductId}"));
            Assert.Contains("bought-together-title", productPage, StringComparison.Ordinal);
            Assert.Contains("related-products-title", productPage, StringComparison.Ordinal);
            var home = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
            Assert.Contains("home-bestsellers-title", home, StringComparison.Ordinal);
            Assert.Contains(b.Name, home, StringComparison.Ordinal);
            Assert.Contains("Đã bán 5", home, StringComparison.Ordinal);

            var cartPage = await client.GetStringAsync("/Home/Cart");
            var token = ReadAntiforgeryToken(cartPage);
            Assert.Contains("cart-suggestions-title", cartPage, StringComparison.Ordinal);
            using var noToken = await client.PostAsJsonAsync("/Home/Recommendations/Cart", new { variantIds = new[] { a1.VariantId } });
            Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
            using var tooMany = await PostWithToken(client, "/Home/Recommendations/Cart", token,
                JsonContent.Create(new { variantIds = Enumerable.Repeat(a1.VariantId, 200).ToArray() }));
            Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
            using var valid = await PostWithToken(client, "/Home/Recommendations/Cart", token,
                JsonContent.Create(new { variantIds = new object[] { a1.VariantId, "rác", -1, int.MaxValue } }));
            valid.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await valid.Content.ReadAsStringAsync());
            Assert.Equal(b.ProductId, json.RootElement[0].GetProperty("productId").GetInt32());
            Assert.Equal("120000", json.RootElement[0].GetProperty("fromPrice").GetString());
            Assert.False(json.RootElement[0].GetProperty("variants")[0].TryGetProperty("stock", out _));

            // Cached sales and pair scores cannot keep a newly stopped product visible.
            b.IsActive = false;
            await db.SaveChangesAsync();
            Assert.DoesNotContain(await ranking.GetTopAsync(30, 5, default), item => item.ProductId == b.ProductId);
            var refreshed = await service.GetProductRecommendationsAsync(a.ProductId, default);
            Assert.DoesNotContain(refreshed.BoughtTogether.Products.Concat(refreshed.Related), item => item.Product.Id == b.ProductId);
        }
        finally
        {
            db.Orders.RemoveRange(orders);
            db.Promotions.Remove(promotion);
            await db.SaveChangesAsync();
            db.ProductVariants.RemoveRange(products.SelectMany(product => product.Variants));
            db.Products.RemoveRange(products);
            db.Categories.Remove(hiddenCategory);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Home_uses_featured_products_when_no_completed_sales_exist()
    {
        var now = new DateTimeOffset(2075, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedClock(now))));
        using var client = factory.CreateClient();
        var home = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        var section = Regex.Match(home, "class=\\\"lumi-bestsellers\\\".*?</section>", RegexOptions.Singleline);
        Assert.True(section.Success);
        Assert.Equal(5, Regex.Matches(section.Value, "data-bestseller-product=").Count);
        Assert.DoesNotContain("Đã bán", section.Value, StringComparison.Ordinal);
        Assert.Contains("/Home/Products?sort=bestseller", section.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_renders_a_working_link_for_the_first_featured_product_in_the_initial_html()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/");
        var carousel = Regex.Match(html, """id="lumi-products-carousel".*?</section>""", RegexOptions.Singleline);
        Assert.True(carousel.Success);

        var firstCard = Regex.Match(carousel.Value, """<article[^>]*data-index="0".*?</article>""", RegexOptions.Singleline);
        var info = Regex.Match(carousel.Value, """<div class="lumi-carousel-info">.*?</div>""", RegexOptions.Singleline);
        Assert.True(firstCard.Success && info.Success);
        var detailPath = Regex.Match(firstCard.Value, "href=\"(/Home/ProductDetail/[0-9]+)\"").Groups[1].Value;
        var name = Regex.Match(firstCard.Value, """<h3[^>]*>([^<]+)</h3>""").Groups[1].Value;
        Assert.NotEmpty(detailPath);
        Assert.NotEmpty(name);
        Assert.Contains($"href=\"{detailPath}\"", info.Value, StringComparison.Ordinal);
        Assert.Contains($">{name}</h3>", info.Value, StringComparison.Ordinal);
        Assert.Matches("""<strong>[^<]+</strong>""", info.Value);
    }
}
