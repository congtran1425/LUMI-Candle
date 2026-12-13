using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Contact_and_newsletter_writes_survive_a_new_app_host()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/Contact"));
        var id = Guid.NewGuid();
        var email = $"subscriber-{id:N}@example.test";
        var contact = new { requestId = id, fullName = "Test Buyer", email, topic = "order", message = "<b>Test message</b>" };

        using var missingToken = await client.PostAsJsonAsync("/Home/Contact", contact);
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        using var invalid = await PostWithToken(client, "/Home/Contact", token, JsonContent.Create(contact with { topic = "invalid" }));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var replies = await Task.WhenAll(
            PostWithToken(client, "/Home/Contact", token, JsonContent.Create(contact)),
            PostWithToken(client, "/Home/Contact", token, JsonContent.Create(contact)));
        foreach (var response in replies)
        {
            using (response) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var conflict = await PostWithToken(client, "/Home/Contact", token, JsonContent.Create(contact with { message = "Changed" }));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var subscriptions = await Task.WhenAll(
            PostWithToken(client, "/Home/SubscribeNewsletter", token, JsonContent.Create(new { email })),
            PostWithToken(client, "/Home/SubscribeNewsletter", token, JsonContent.Create(new { email = email.ToUpperInvariant() })));
        foreach (var response in subscriptions)
        {
            using (response) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var nextHost = CreateDatabaseFactory();
        using var nextClient = nextHost.CreateClient();
        var support = await nextClient.GetStringAsync("/Admin/Support");
        Assert.Contains("&lt;b&gt;Test message&lt;/b&gt;", support, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>Test message</b>", support, StringComparison.Ordinal);
        Assert.Contains(email, support, StringComparison.OrdinalIgnoreCase);
        await using var scope = nextHost.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.ContactMessages.CountAsync(x => x.RequestId == id));
        Assert.Equal(1, await db.NewsletterSubscriptions.CountAsync(x => x.EmailKey == email.ToUpperInvariant()));
    }

    [Fact]
    public async Task Communication_forms_reject_public_posts_in_production()
    {
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await client.GetStringAsync("/Home/Contact");
        Assert.Contains("data-enabled=\"false\"", page, StringComparison.Ordinal);
        var token = ReadAntiforgeryToken(page);
        var request = new { requestId = Guid.NewGuid(), fullName = "Test Buyer", email = "public@example.test", topic = "order", message = "Production test" };
        using var contact = await PostWithToken(client, "/Home/Contact", token, JsonContent.Create(request));
        using var newsletter = await PostWithToken(client, "/Home/SubscribeNewsletter", token, JsonContent.Create(new { request.email }));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, contact.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, newsletter.StatusCode);
        using var support = await client.GetAsync("/Admin/Support");
        using var dashboard = await client.GetAsync("/Admin/Dashboard/Data");
        Assert.Equal(HttpStatusCode.Redirect, support.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, dashboard.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ContactMessages.AnyAsync(x => x.RequestId == request.requestId));
    }

    [Fact]
    public async Task Dashboard_uses_completed_cod_and_groups_order_dates_in_Vietnam_time()
    {
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(2042, 1, 1, 0, 0, 0, TimeSpan.Zero)))));
        using var client = factory.CreateClient();
        const string url = "/Admin/Dashboard/Data";
        var before = (await client.GetFromJsonAsync<AdminDashboard>(url))!;
        var prefix = Guid.NewGuid().ToString("N");
        Order MakeOrder(int suffix, DateTime placed, string status, decimal? total) => new()
        {
            CheckoutRequestId = Guid.NewGuid(),
            OrderCode = $"TEST-{prefix}-{suffix}",
            RecipientName = "Dashboard test buyer",
            Phone = "0900000033",
            ShippingAddress = "Dashboard disposable LocalDB address",
            OrderDate = placed,
            Status = status,
            Subtotal = 40000,
            ShippingFee = total - 40000m,
            TotalAmount = total
        };

        var beforeVietnamYear = new DateTime(2041, 12, 31, 16, 59, 59, DateTimeKind.Utc);
        var startsVietnamYear = beforeVietnamYear.AddSeconds(1);
        var beforeVietnamFebruary = new DateTime(2042, 1, 31, 16, 59, 59, DateTimeKind.Utc);
        var startsVietnamFebruary = beforeVietnamFebruary.AddSeconds(1);
        var pending = MakeOrder(5, startsVietnamFebruary.AddHours(1), OrderStatuses.Pending, null);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Orders.AddRange(MakeOrder(1, beforeVietnamYear, OrderStatuses.Completed, 40000),
            MakeOrder(2, startsVietnamYear, OrderStatuses.Completed, 42000),
            MakeOrder(3, startsVietnamFebruary, OrderStatuses.Completed, 43000),
            MakeOrder(4, beforeVietnamFebruary, OrderStatuses.Cancelled, 49000), pending);
        await db.SaveChangesAsync();

        var after = (await client.GetFromJsonAsync<AdminDashboard>(url))!;
        decimal Money(string amount) => decimal.Parse(amount, CultureInfo.InvariantCulture);
        Assert.Equal(2042, after.Year);
        Assert.Equal(5, after.OrderCount - before.OrderCount);
        Assert.Equal(125000, Money(after.Revenue) - Money(before.Revenue));
        Assert.Equal(12, after.MonthlyRevenue.Count);
        Assert.Equal(42000, Money(after.MonthlyRevenue[0]) - Money(before.MonthlyRevenue[0]));
        Assert.Equal(43000, Money(after.MonthlyRevenue[1]) - Money(before.MonthlyRevenue[1]));
        Assert.Equal(1, after.StatusCounts[OrderStatuses.Pending] - before.StatusCounts.GetValueOrDefault(OrderStatuses.Pending));
        Assert.Equal(5, after.RecentOrders.Count);
        Assert.Equal(pending.OrderCode, after.RecentOrders[0].OrderCode);
        Assert.Null(after.RecentOrders[0].TotalAmount);
    }

    [Fact]
    public async Task Homepage_features_the_five_new_candles()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        var home = await client.GetStringAsync("/");
        string[] featured = ["CANDLE-COF-005", "CANDLE-SAN-006", "CANDLE-BLD-009", "CANDLE-BLD-008", "CANDLE-BLD-007"];
        foreach (var sku in featured)
            Assert.Contains($"data-favorite-sku=\"{sku}\"", home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seeded_photos_match_the_variant_and_cover_even_when_product_ids_differ()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<ICustomerCatalogService>();
        var products = await catalog.GetActiveProductsAsync();

        // The first entry per SKU is the default cover. Checking just the SKU would miss swapped photos.
        var expected = new Dictionary<string, (string Variant, string Suffix)[]>
        {
            ["CANDLE-LAV-001"] = [("150g - Bấc cotton", "-150g-cotton.webp"), ("150g - Bấc gỗ", "-150g-wood.webp")],
            ["CANDLE-VAN-002"] = [("150g - Hũ trắng sữa", ".png"), ("250g - Hũ trắng sữa", "-250g.webp")],
            ["CANDLE-ROS-003"] = [("180g - Hũ gốm", ".png")],
            ["CANDLE-CIT-004"] = [("150g - Bấc cotton", ".png")],
            ["CANDLE-COF-005"] = [("150g - Hũ thủy tinh nâu", ".png"), ("250g - Hũ thủy tinh nâu", "-250g.webp")],
            ["CANDLE-SAN-006"] = [("200g - Bấc gỗ", ".png"), ("300g - Bấc gỗ", "-300g.webp")],
            ["CANDLE-BLD-007"] = [("160g - Hũ mờ pastel", ".png"), ("260g - Hũ mờ pastel", "-260g.webp")],
            ["CANDLE-BLD-008"] = [("100g - Hũ thiếc du lịch", ".png"), ("200g - Hũ thủy tinh", "-200g.webp")],
            ["CANDLE-BLD-009"] = [("220g - Hũ Terrazzo", ".png"), ("320g - Hũ Terrazzo", "-320g.webp")],
            ["CANDLE-GFT-010"] = [("Hộp quà cơ bản", ".png")]
        };
        foreach (var (sku, photos) in expected)
        {
            var product = Assert.Single(products, item => item.Sku == sku);
            var cover = Assert.Single(product.Variants, variant => variant.IsCover);
            Assert.Equal(photos[0].Variant, cover.Name);
            Assert.Equal(cover.ImagePath, product.ImagePath);
            Assert.Equal(photos.Length, product.Variants.Count);
            foreach (var (name, suffix) in photos)
            {
                var variant = Assert.Single(product.Variants, item => item.Name == name);
                var path = $"/images/products/defaults/{sku}{suffix}";
                Assert.Equal("~" + path, variant.ImagePath);
                using var response = await client.GetAsync(path);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(suffix == ".png" ? "image/png" : "image/webp", response.Content.Headers.ContentType?.MediaType);
            }
        }
    }

    [Fact]
    public async Task Homepage_reads_live_variant_prices_and_archived_products_disappear()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await db.Products.Include(x => x.Variants).SingleAsync(x => x.SKU == "CANDLE-COF-005");
        var previousPrices = product.Variants.ToDictionary(x => x.VariantId, x => x.Price);
        var wasActive = product.IsActive;
        try
        {
            foreach (var variant in product.Variants) variant.Price = 654321;
            await db.SaveChangesAsync();
            var page = await client.GetStringAsync("/");
            Assert.Contains("654.321", page, StringComparison.Ordinal);
            Assert.Contains($"href=\"/Home/ProductDetail/{product.ProductId}\"", page, StringComparison.Ordinal);

            product.IsActive = false;
            await db.SaveChangesAsync();
            var updated = await client.GetStringAsync("/");
            Assert.DoesNotContain($"data-favorite-sku=\"{product.SKU}\"", updated, StringComparison.Ordinal);
            Assert.Contains("data-favorite-sku=\"CANDLE-LAV-001\"", updated, StringComparison.Ordinal);
        }
        finally
        {
            product.IsActive = wasActive;
            foreach (var variant in product.Variants) variant.Price = previousPrices[variant.VariantId];
            await db.SaveChangesAsync();
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
