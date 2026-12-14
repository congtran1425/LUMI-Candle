using System.Net;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Analytics_compares_Vietnam_periods_and_counts_only_completed_COD_and_products()
    {
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(2044, 6, 18, 4, 0, 0, TimeSpan.Zero)))));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variants = await db.ProductVariants.Include(variant => variant.Product)
            .Where(variant => variant.Product.SKU == "CANDLE-LAV-001").OrderBy(variant => variant.VariantId).ToArrayAsync();

        var firstUtc = new DateTime(2044, 6, 11, 17, 0, 0, DateTimeKind.Utc);
        var endUtc = firstUtc.AddDays(7);
        Order MakeOrder(DateTime placed, string status, ProductVariant variant, int quantity, decimal price, decimal? fee)
        {
            var subtotal = quantity * price;
            return new Order
            {
                CheckoutRequestId = Guid.NewGuid(),
                OrderCode = $"ANALYTICS-{Guid.NewGuid():N}",
                RecipientName = "Analytics test buyer",
                Phone = "0900000033",
                ShippingAddress = "Analytics disposable LocalDB address",
                OrderDate = placed,
                Status = status,
                Subtotal = subtotal,
                ShippingFee = fee,
                TotalAmount = subtotal + fee,
                Items =
                [
                    new OrderItem
                    {
                        VariantId = variant.VariantId,
                        ProductNameSnapshot = variant.Product.Name,
                        ProductSKUSnapshot = variant.Product.SKU,
                        VariantNameSnapshot = variant.Name,
                        UnitPrice = price,
                        Quantity = quantity,
                        LineTotal = subtotal
                    }
                ]
            };
        }

        var orders = new[]
        {
            MakeOrder(firstUtc.AddDays(-7).AddSeconds(-1), OrderStatuses.Completed, variants[0], 5, 100000, 0),
            MakeOrder(firstUtc.AddSeconds(-1), OrderStatuses.Completed, variants[0], 2, 40000, 20000),
            MakeOrder(firstUtc, OrderStatuses.Completed, variants[0], 2, 70000, 10000),
            MakeOrder(firstUtc.AddHours(3), OrderStatuses.Processing, variants[0], 9, 45000, 15000),
            MakeOrder(firstUtc.AddDays(1), OrderStatuses.Cancelled, variants[0], 6, 75000, 10000),
            MakeOrder(firstUtc.AddDays(2), OrderStatuses.Pending, variants[0], 1, 30000, null),
            MakeOrder(endUtc.AddSeconds(-1), OrderStatuses.Completed, variants[1], 3, 50000, 0),
            MakeOrder(firstUtc.AddDays(3), OrderStatuses.Completed, variants[0], 10, 90000, 30000),
            MakeOrder(endUtc, OrderStatuses.Completed, variants[0], 7, 150000, 0)
        };
        var sandbox = orders[^2];
        sandbox.PaymentMethod = OrderPaymentMethods.ZaloPay;
        sandbox.ShippingMethodCode = "standard";
        sandbox.ShippingMethodName = "Giao tiêu chuẩn";
        sandbox.RecipientEmail = "analytics-sandbox@example.test";
        db.Orders.AddRange(orders);
        await db.SaveChangesAsync();

        try
        {
            var service = scope.ServiceProvider.GetRequiredService<AdminDashboardQueryService>();
            var analytics = await service.GetAnalyticsAsync(7, default);
            Assert.Equal(new DateOnly(2044, 6, 12), analytics.StartDate);
            Assert.Equal(new DateOnly(2044, 6, 18), analytics.EndDate);
            Assert.Equal(5, analytics.Current.Orders);
            Assert.Equal(2, analytics.Current.Completed);
            Assert.Equal(300000m, analytics.Current.Revenue);
            Assert.Equal(150000m, analytics.Current.AverageOrderValue);
            Assert.Equal(1, analytics.Previous.Orders);
            Assert.Equal(100000m, analytics.Previous.Revenue);
            Assert.Equal(1, analytics.StatusCounts[OrderStatuses.Cancelled]);
            Assert.Equal(1, analytics.StatusCounts[OrderStatuses.Pending]);
            Assert.Equal(7, analytics.Trend.Count);
            Assert.Equal(150000m, analytics.Trend[0].Revenue);
            Assert.Equal(0m, analytics.Trend[1].Revenue);
            Assert.Equal(150000m, analytics.Trend[^1].Revenue);
            Assert.Equal(100000m, analytics.Trend[^1].PreviousRevenue);
            var product = Assert.Single(analytics.Products);
            Assert.Equal(5, product.Units);
            Assert.Equal(290000m, product.Merchandise);
            Assert.Equal("CANDLE-LAV-001", product.Sku);

            var longer = await service.GetAnalyticsAsync(30, default);
            Assert.Equal(7, longer.Current.Orders);
            Assert.Equal(900000m, longer.Current.Revenue);
            Assert.Equal(30, (await service.GetAnalyticsAsync(-1, default)).PeriodDays);

            using var redirect = await client.GetAsync("/Admin");
            Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
            Assert.Equal("/Admin/Analytics", redirect.Headers.Location?.ToString());
            using var response = await client.GetAsync("/Admin/Analytics?days=7");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            Assert.Contains("300.000", page, StringComparison.Ordinal);
            Assert.Contains("CANDLE-LAV-001", page, StringComparison.Ordinal);
            Assert.Contains("analytics-trend-data", page, StringComparison.Ordinal);
        }
        finally
        {
            db.Orders.RemoveRange(orders);
            await db.SaveChangesAsync();
        }
    }
}
