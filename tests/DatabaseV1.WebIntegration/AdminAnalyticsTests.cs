using System.Net;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Identity;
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

    [Fact]
    public async Task Analytics_reports_real_customer_activity_and_pending_quantities_by_variant()
    {
        var clock = new FixedClock(new DateTimeOffset(2049, 6, 18, 4, 0, 0, TimeSpan.Zero));
        var firstUtc = new DateTime(2049, 6, 11, 17, 0, 0, DateTimeKind.Utc);
        var marker = Guid.NewGuid().ToString("N")[..8];
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(clock)));
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var created = new List<CustomerUser>();
        var orders = new List<Order>();
        var product = new Product
        {
            SKU = "ANALYTICS-" + marker,
            Name = "Dashboard test " + marker,
            CategoryId = 1,
            ScentGroupId = 1,
            CreatedAt = firstUtc,
            Variants =
            [
                new ProductVariant { Name = "150g", Price = 100000, Stock = 5, CreatedAt = firstUtc },
                new ProductVariant { Name = "250g", Price = 100000, Stock = 6, CreatedAt = firstUtc }
            ]
        };

        async Task<CustomerUser> MakeCustomer(string name, DateTime createdAt, bool admin = false)
        {
            var email = $"{marker}-{created.Count}@example.test";
            var user = new CustomerUser { UserName = email, Email = email, DisplayName = name, CreatedAt = createdAt };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            created.Add(user);
            Assert.True((await users.AddToRoleAsync(user, CustomerAccountDefaults.Role)).Succeeded);
            if (admin) Assert.True((await users.AddToRoleAsync(user, AdminAccessOptions.Role)).Succeeded);
            return user;
        }

        try
        {
            if (!await roles.RoleExistsAsync(AdminAccessOptions.Role))
            {
                var role = await roles.CreateAsync(new IdentityRole(AdminAccessOptions.Role));
                Assert.True(role.Succeeded || await roles.RoleExistsAsync(AdminAccessOptions.Role));
            }

            var repeat = await MakeCustomer("Khách quay lại " + marker, firstUtc.AddDays(-30));
            var newBuyer = await MakeCustomer("Tên tài khoản " + marker, firstUtc);
            var firstTime = await MakeCustomer("Khách cũ mua lần đầu " + marker, firstUtc.AddDays(-20));
            var cancelled = await MakeCustomer("Chỉ hủy " + marker, firstUtc.AddHours(1));
            var sandbox = await MakeCustomer("Chỉ giao dịch mẫu " + marker, firstUtc.AddHours(1));
            var admin = await MakeCustomer("Admin " + marker, firstUtc.AddHours(1), admin: true);
            db.CustomerProfiles.Add(new CustomerProfile
            {
                UserId = newBuyer.Id,
                FullName = "Ngọc Hà " + marker,
                Phone = "0900099371"
            });

            db.Products.Add(product);
            await db.SaveChangesAsync();
            var variants = product.Variants.ToArray();

            Order MakeOrder(CustomerUser? customer, DateTime placed, string status, int a, int b = 0, bool isSandbox = false)
            {
                var order = new Order
                {
                    CheckoutRequestId = Guid.NewGuid(),
                    OrderCode = $"AN69-{Guid.NewGuid():N}",
                    CustomerUserId = customer?.Id,
                    RecipientName = "Buyer " + marker,
                    Phone = "0900000012",
                    ShippingAddress = "Isolated analytics test",
                    OrderDate = placed,
                    Status = status,
                    Subtotal = (a + b) * 100000m,
                    ShippingFee = 10000m,
                    TotalAmount = (a + b) * 100000m + 10000m
                };
                foreach (var (variant, quantity) in new[] { (variants[0], a), (variants[1], b) })
                {
                    if (quantity == 0) continue;
                    order.Items.Add(new OrderItem
                    {
                        VariantId = variant.VariantId,
                        ProductNameSnapshot = product.Name,
                        ProductSKUSnapshot = product.SKU,
                        VariantNameSnapshot = variant.Name,
                        UnitPrice = variant.Price,
                        Quantity = quantity,
                        LineTotal = variant.Price * quantity
                    });
                }
                if (isSandbox)
                {
                    order.PaymentMethod = OrderPaymentMethods.ZaloPay;
                    order.ShippingMethodCode = "standard";
                    order.ShippingMethodName = "Giao tiêu chuẩn";
                    order.RecipientEmail = "sandbox@example.test";
                }
                return order;
            }

            orders.AddRange(
            [
                MakeOrder(repeat, firstUtc.AddDays(-14), OrderStatuses.Completed, 2),
                MakeOrder(repeat, firstUtc.AddDays(1), OrderStatuses.Pending, 3, 1),
                MakeOrder(repeat, firstUtc.AddDays(2), OrderStatuses.Completed, 2),
                MakeOrder(newBuyer, firstUtc, OrderStatuses.Completed, 1),
                MakeOrder(newBuyer, firstUtc.AddDays(3), OrderStatuses.Processing, 4),
                MakeOrder(firstTime, firstUtc.AddDays(4), OrderStatuses.Shipping, 5),
                MakeOrder(null, firstUtc.AddDays(-30), OrderStatuses.Pending, 2),
                MakeOrder(null, firstUtc.AddDays(5), OrderStatuses.Pending, 0, 2),
                MakeOrder(null, firstUtc.AddDays(6), OrderStatuses.Cancelled, 0, 99),
                MakeOrder(cancelled, firstUtc.AddDays(5), OrderStatuses.Cancelled, 99),
                MakeOrder(sandbox, firstUtc.AddDays(5), OrderStatuses.Completed, 99, isSandbox: true),
                MakeOrder(null, firstUtc.AddDays(5), OrderStatuses.Pending, 99, isSandbox: true),
                MakeOrder(admin, firstUtc.AddDays(5), OrderStatuses.Completed, 99)
            ]);
            db.Orders.AddRange(orders);
            await db.SaveChangesAsync();

            var service = scope.ServiceProvider.GetRequiredService<AdminDashboardQueryService>();
            var analytics = await service.GetAnalyticsAsync(7, default);
            var customers = analytics.Customers;
            Assert.True(customers.Total >= 5);
            Assert.Equal(3, customers.NewCustomers);
            Assert.True(customers.Purchased >= 2);
            Assert.Equal(3, customers.Placed);
            Assert.Equal(1, customers.Repeat);
            Assert.Equal(2, customers.FirstTime);
            Assert.Equal(customers.Placed, customers.FirstTime + customers.Repeat);
            Assert.Equal(1, customers.GuestOrders);
            Assert.Collection(customers.TopCustomers,
                customer =>
                {
                    Assert.Equal(repeat.DisplayName, customer.Name);
                    Assert.Equal(210000m, customer.TotalSpent);
                },
                customer =>
                {
                    Assert.Equal("Ngọc Hà " + marker, customer.Name);
                    Assert.Equal(110000m, customer.TotalSpent);
                });

            var pending = analytics.PendingShipment;
            var firstVariant = Assert.Single(pending.Products, row => row.VariantId == variants[0].VariantId);
            var secondVariant = Assert.Single(pending.Products, row => row.VariantId == variants[1].VariantId);
            Assert.Equal(new AdminShipmentQuantities(5, 4, 5), firstVariant.Quantities);
            Assert.Equal(new AdminShipmentQuantities(3, 0, 0), secondVariant.Quantities);
            Assert.True(firstVariant.IsLowStock);
            Assert.False(secondVariant.IsLowStock);
            Assert.True(pending.OrderCount >= 5);
            Assert.True(pending.Quantities.Total >= 17);
            if (pending.RemainingProducts == 0)
                Assert.Equal(pending.Quantities.Total, pending.Products.Sum(row => row.Quantities.Total));
            var longer = await service.GetAnalyticsAsync(30, default);
            var oldPending = Assert.Single(longer.PendingShipment.Products, row => row.VariantId == variants[0].VariantId);
            Assert.Equal(firstVariant.Quantities, oldPending.Quantities);

            var html = WebUtility.HtmlDecode(await client.GetStringAsync("/Admin/Analytics?days=7"));
            Assert.Contains("Khách hàng trong kỳ", html, StringComparison.Ordinal);
            Assert.Contains("Sản phẩm chờ giao", html, StringComparison.Ordinal);
            Assert.Contains($"data-analytics-shipment-row=\"{variants[0].VariantId}\"", html, StringComparison.Ordinal);
            Assert.Contains($"variantId={variants[0].VariantId}", html, StringComparison.Ordinal);
            Assert.Contains("from=analytics", html, StringComparison.Ordinal);
            Assert.Contains("data-low-stock=\"true\"", html, StringComparison.Ordinal);
            Assert.Contains("Ngọc Hà " + marker, html, StringComparison.Ordinal);
            Assert.DoesNotContain(newBuyer.Email!, html, StringComparison.Ordinal);
            Assert.DoesNotContain("0900099371", html, StringComparison.Ordinal);
        }
        finally
        {
            var orderIds = orders.Select(order => order.OrderId).ToArray();
            await db.Orders.Where(order => orderIds.Contains(order.OrderId)).ExecuteDeleteAsync();
            var ids = created.Select(user => user.Id).ToArray();
            await db.Users.Where(user => ids.Contains(user.Id)).ExecuteDeleteAsync();
            if (product.ProductId > 0)
            {
                await db.ProductVariants.Where(variant => variant.ProductId == product.ProductId).ExecuteDeleteAsync();
                await db.Products.Where(row => row.ProductId == product.ProductId).ExecuteDeleteAsync();
            }
        }
    }

}
