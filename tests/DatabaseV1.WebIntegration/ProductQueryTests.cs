using System.Net.Http.Json;
using System.Text.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Promotions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Product_query_filters_variants_facets_prices_reviews_and_completed_sales()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var users = services.GetRequiredService<UserManager<CustomerUser>>();
        var pricing = services.GetRequiredService<IPricingService>();
        var catalog = services.GetRequiredService<ICatalogService>();
        var key = "Q66-" + Guid.NewGuid().ToString("N")[..16];
        var now = DateTime.UtcNow;
        var user = new CustomerUser { Email = key + "@example.test", UserName = key + "@example.test", DisplayName = "Filter buyer" };

        ProductVariant Variant(string name, int weight, string wick, decimal price, int stock, bool active = true) =>
            new() { Name = name, WeightGrams = weight, WickType = wick, Price = price, Stock = stock, IsActive = active,
                ImagePath = "/images/products/defaults/CANDLE-LAV-001.png" };
        Product Make(string suffix, int category, int scent, DateTime created, params ProductVariant[] variants) =>
            new() { SKU = key + "-" + suffix, Name = key + " " + suffix, CategoryId = category, ScentGroupId = scent,
                CreatedAt = created, ImagePath = "/images/products/defaults/CANDLE-LAV-001.png", Variants = variants };

        var hiddenCategory = new Category { Name = key, IsActive = false };
        db.Categories.Add(hiddenCategory);
        await db.SaveChangesAsync();

        var first = Make("A", 1, 1, now.AddDays(-3), Variant("150g cotton", 150, "cotton", 180_000, 10),
            Variant("300g wood", 300, "wood", 210_000, 5));
        var second = Make("B", 1, 2, now.AddDays(-2), Variant("150g wood", 150, "wood", 260_000, 10),
            Variant("300g cotton", 300, "cotton", 310_000, 4));
        var third = Make("C", 2, 2, now.AddDays(-1), Variant("150g wood", 150, "wood", 280_000, 0));
        var hidden = Make("Hidden", hiddenCategory.CategoryId, 1, now, Variant("150g wood", 150, "wood", 90_000, 4));
        var stopped = Make("Stopped", 1, 1, now, Variant("150g wood", 150, "wood", 95_000, 4));
        stopped.IsActive = false;
        var inactive = Make("Inactive", 1, 1, now, Variant("150g wood", 150, "wood", 95_000, 4, false));
        var products = new[] { first, second, third, hidden, stopped, inactive };
        var orderIds = new List<int>();
        var promotions = new List<int>();

        try
        {
            db.Products.AddRange(products);
            await db.SaveChangesAsync();
            Assert.True((await users.CreateAsync(user)).Succeeded);

            Task<ProductQueryResult?> Query(string filters = "") =>
                client.GetFromJsonAsync<ProductQueryResult>("/Home/Products/Data?q=" + key + filters);
            Assert.Equal(3, (await Query())!.Total);
            var intersection = (await Query("&cat=2&scent=1,2"))!;
            Assert.Equal(third.ProductId, Assert.Single(intersection.Items).Id);
            var both = (await Query("&w=150-200&wick=wood&sort=price_asc"))!;
            Assert.Equal(new[] { second.ProductId, third.ProductId }, both.Items.Select(row => row.Id).ToArray());
            Assert.Equal(second.ProductId, Assert.Single((await Query("&w=150-200&wick=wood&stock=1"))!.Items).Id);
            Assert.Equal(new[] { second.ProductId, third.ProductId },
                (await Query("&min=300000&max=200000&sort=price_asc"))!.Items.Select(row => row.Id));
            Assert.Equal(new[] { third.ProductId, second.ProductId, first.ProductId },
                (await Query("&sort=newest"))!.Items.Select(row => row.Id));
            var facets = (await Query("&scent=1"))!.Facets;
            Assert.Equal(2, facets.ScentGroups.Single(option => option.Value == "2").Count);
            Assert.Equal(1, facets.ScentGroups.Single(option => option.Value == "1").Count);
            var malformed = (await Query("&cat=xyz&sort=invalid&page=999"))!;
            Assert.Equal("featured", malformed.Query.Sort);
            Assert.Equal(1, malformed.Query.Page);
            Assert.Equal(3, malformed.Total);

            var variant = second.Variants.First();
            var back = new Promotion
            {
                Name = "Filter background " + key, Kind = PromotionKinds.Normal, Scope = PromotionScopes.Selected,
                StartsAt = now.AddDays(-1), IsActive = true, CreatedAt = now, UpdatedAt = now,
                Items = [new PromotionItem { VariantId = variant.VariantId, SalePrice = 230_000 }]
            };
            var flash = new Promotion
            {
                Name = "Filter flash " + key, Kind = PromotionKinds.Flash, Scope = PromotionScopes.Selected,
                StartsAt = now.AddMinutes(-5), EndsAt = now.AddHours(1), IsActive = true, CreatedAt = now, UpdatedAt = now,
                Items = [new PromotionItem { VariantId = variant.VariantId, SalePrice = 190_000, QuantityLimit = 1 }]
            };
            db.Promotions.AddRange(back, flash);
            await db.SaveChangesAsync();
            promotions.AddRange([back.PromotionId, flash.PromotionId]);

            async Task<Order> OrderFor(Product product, ProductVariant row, string status, int quantity,
                int? promotion = null, decimal? price = null)
            {
                var unit = price ?? row.Price;
                var subtotal = quantity * unit;
                var order = new Order
                {
                    OrderCode = "FILT-" + Guid.NewGuid().ToString("N"), CheckoutRequestId = Guid.NewGuid(), CustomerUserId = user.Id,
                    RecipientName = user.DisplayName, Phone = "0900000021", ShippingAddress = "Filter test address",
                    OrderDate = now.AddMinutes(-1), Status = status, Subtotal = subtotal, ShippingFee = 0, TotalAmount = subtotal,
                    Items = [new OrderItem { VariantId = row.VariantId, ProductNameSnapshot = product.Name, ProductSKUSnapshot = product.SKU,
                        VariantNameSnapshot = row.Name, PromotionId = promotion, UnitPrice = unit, Quantity = quantity, LineTotal = subtotal }]
                };
                db.Orders.Add(order);
                await db.SaveChangesAsync();
                orderIds.Add(order.OrderId);
                return order;
            }

            var flashCard = Assert.Single((await Query("&sale=1&w=150-200&wick=wood&max=199999"))!.Items);
            Assert.Equal(second.ProductId, flashCard.Id);
            Assert.Equal(190_000m, flashCard.Price);
            Assert.Equal(260_000m, flashCard.OriginalPrice);
            Assert.Equal(190_000m, (await pricing.GetEffectivePricesAsync([variant.VariantId], now, default))[variant.VariantId].Price);
            var reservedFlash = await OrderFor(second, variant, OrderStatuses.Pending, 1, flash.PromotionId, 190_000);
            var fallbackCard = Assert.Single((await Query("&sale=1&w=150-200&wick=wood&min=200000"))!.Items);
            Assert.Equal(230_000m, fallbackCard.Price);
            Assert.Equal(230_000m, (await pricing.GetEffectivePricesAsync([variant.VariantId], now, default))[variant.VariantId].Price);
            reservedFlash.Status = OrderStatuses.Cancelled;
            await db.SaveChangesAsync();
            Assert.Equal(190_000m, Assert.Single((await Query("&sale=1&w=150-200&wick=wood"))!.Items).Price);

            var soldA = await OrderFor(first, first.Variants.First(), OrderStatuses.Completed, 2);
            var soldB = await OrderFor(second, variant, OrderStatuses.Completed, 5);
            var deletedReviewOrder = await OrderFor(first, first.Variants.Last(), OrderStatuses.Completed, 1);
            await OrderFor(first, first.Variants.First(), OrderStatuses.Cancelled, 100);
            await OrderFor(third, third.Variants.First(), OrderStatuses.Pending, 200);
            var sandbox = await OrderFor(third, third.Variants.First(), OrderStatuses.Completed, 200);
            sandbox.PaymentMethod = OrderPaymentMethods.ZaloPay;
            sandbox.ShippingMethodCode = "standard";
            sandbox.ShippingMethodName = "Giao tiêu chuẩn";
            sandbox.RecipientEmail = user.Email;
            await db.SaveChangesAsync();
            Assert.Equal(new[] { second.ProductId, first.ProductId, third.ProductId },
                (await Query("&sort=bestseller"))!.Items.Select(row => row.Id));

            ProductReview Review(Product product, Order order, byte rating, bool deleted = false) =>
                new() { ProductId = product.ProductId, OrderItemId = order.Items.Single().OrderItemId, CustomerUserId = user.Id,
                    ReviewerName = user.DisplayName, VariantNameSnapshot = order.Items.Single().VariantNameSnapshot,
                    Rating = rating, Comment = "Filter regression", CreatedAt = now, DeletedAt = deleted ? now : null };
            db.ProductReviews.AddRange(Review(first, soldA, 4), Review(second, soldB, 5), Review(first, deletedReviewOrder, 1, true));
            await db.SaveChangesAsync();
            Assert.Equal(second.ProductId, Assert.Single((await Query("&rating=5"))!.Items).Id);
            Assert.Equal(new[] { second.ProductId, first.ProductId }, (await Query("&rating=4&sort=rating"))!.Items.Select(row => row.Id));

            // Older callers omit the new fields. Preserve values; explicit null clears them.
            var current = (await catalog.GetAdminCatalogAsync(productId: second.ProductId)).Products.Single();
            var currentVariant = current.Variants.Single(row => row.Id == variant.VariantId);
            var oldPayload = JsonSerializer.Serialize(new
            {
                id = currentVariant.Id, name = currentVariant.Name, price = currentVariant.Price,
                isActive = true, rowVersion = currentVariant.RowVersion
            });
            var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var oldInput = JsonSerializer.Deserialize<SaveAdminVariantRequest>(oldPayload, jsonOptions)!;
            Assert.False(oldInput.WeightGramsSpecified);
            Assert.False(oldInput.WickTypeSpecified);
            async Task<AdminCatalogProduct> Save(AdminCatalogProduct product, SaveAdminVariantRequest input) =>
                await catalog.UpdateAdminProductAsync(product.Id, new SaveAdminProductRequest
                {
                    Sku = product.Sku, Name = product.Name, CategoryId = product.CategoryId,
                    ScentGroupId = product.ScentGroupId, IsActive = true, UpdatedAt = product.UpdatedAt, Variants = [input]
                });
            var updated = await Save(current, oldInput);
            var kept = updated.Variants.Single(row => row.Id == currentVariant.Id);
            Assert.Equal(150, kept.WeightGrams);
            Assert.Equal("wood", kept.WickType);
            var explicitClear = new SaveAdminVariantRequest { Id = kept.Id, Name = kept.Name, Price = decimal.Parse(kept.Price),
                RowVersion = kept.RowVersion, IsActive = true, WeightGrams = null, WickType = null };
            var cleared = (await Save(updated, explicitClear)).Variants.Single(row => row.Id == kept.Id);
            Assert.Null(cleared.WeightGrams);
            Assert.Null(cleared.WickType);
        }
        finally
        {
            db.ChangeTracker.Clear();
            var ids = products.Where(product => product.ProductId > 0).Select(product => product.ProductId).ToArray();
            await db.ProductReviews.Where(review => ids.Contains(review.ProductId)).ExecuteDeleteAsync();
            await db.Orders.Where(order => orderIds.Contains(order.OrderId)).ExecuteDeleteAsync();
            await db.Promotions.Where(promotion => promotions.Contains(promotion.PromotionId)).ExecuteDeleteAsync();
            await db.ProductVariants.Where(variant => ids.Contains(variant.ProductId)).ExecuteDeleteAsync();
            await db.Products.Where(product => ids.Contains(product.ProductId)).ExecuteDeleteAsync();
            await db.Categories.Where(category => category.CategoryId == hiddenCategory.CategoryId).ExecuteDeleteAsync();
            if (await db.Users.AnyAsync(row => row.Id == user.Id)) await users.DeleteAsync(user);
        }
    }

    [Fact]
    public async Task Product_query_pages_in_sql_and_supports_accumulated_navigation()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var key = "PAGE66-" + Guid.NewGuid().ToString("N")[..16];
        var products = Enumerable.Range(1, 13).Select(index => new Product
        {
            SKU = key + "-" + index, Name = key + " " + index, CategoryId = 1, ScentGroupId = 1,
            Variants = [new() { Name = "150g - Bấc cotton", Price = 100_000 + index, Stock = 1,
                WeightGrams = 150, WickType = "cotton", ImagePath = "/images/products/defaults/CANDLE-LAV-001.png" }]
        }).ToArray();

        try
        {
            db.Products.AddRange(products);
            await db.SaveChangesAsync();
            var route = "/Home/Products/Data?sort=price_asc&q=" + key;
            var first = (await client.GetFromJsonAsync<ProductQueryResult>(route))!;
            Assert.Equal(13, first.Total);
            Assert.Equal(12, first.Items.Count);
            Assert.True(first.HasMore);
            var next = (await client.GetFromJsonAsync<ProductQueryResult>(route + "&page=2"))!;
            Assert.Single(next.Items);
            Assert.Equal(100_013m, next.Items[0].Price);
            Assert.False(next.HasMore);
            var accumulated = (await client.GetFromJsonAsync<ProductQueryResult>(route + "&page=2&previous=1"))!;
            Assert.Equal(13, accumulated.Items.Count);
            var html = await client.GetStringAsync("/Home/Search?q=" + key + "&sort=price_asc&page=2");
            Assert.Contains(products[^1].SKU, html);
            using var data = JsonDocument.Parse(await client.GetStringAsync(route));
            Assert.False(data.RootElement.GetProperty("items")[0].TryGetProperty("stock", out _));
        }
        finally
        {
            var ids = products.Select(product => product.ProductId).ToArray();
            db.ChangeTracker.Clear();
            await db.ProductVariants.Where(variant => ids.Contains(variant.ProductId)).ExecuteDeleteAsync();
            await db.Products.Where(product => ids.Contains(product.ProductId)).ExecuteDeleteAsync();
        }
    }
}
