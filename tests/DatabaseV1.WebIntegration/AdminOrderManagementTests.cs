using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Admin_order_list_filters_Vietnam_dates_and_paginates_with_status_counts()
    {
        var vietnamMidnightUtc = new DateTime(2044, 6, 17, 17, 0, 0, DateTimeKind.Utc);
        var marker = Guid.NewGuid().ToString("N")[..8];
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(vietnamMidnightUtc.AddHours(5))))));
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        Order MakeOrder(int number, DateTime date, string status)
        {
            var completed = status == OrderStatuses.Completed;
            return new Order
            {
                OrderCode = $"LIST-{marker}-{number:D2}",
                CheckoutRequestId = Guid.NewGuid(),
                RecipientName = $"Đặng Thu Hương {marker}",
                Phone = number == 0 ? "0900700017" : "0900700098",
                ShippingAddress = "Isolated order-list test",
                OrderDate = date,
                Status = status,
                Subtotal = 100000,
                ShippingFee = completed ? 15000 : null,
                TotalAmount = completed ? 115000 : null
            };
        }

        var pending = Enumerable.Range(0, 12)
            .Select(number => MakeOrder(number, vietnamMidnightUtc.AddMinutes(number), OrderStatuses.Pending))
            .ToArray();
        var orders = pending.Concat(
        [
            MakeOrder(12, vietnamMidnightUtc.AddMinutes(30), OrderStatuses.Completed),
            MakeOrder(13, vietnamMidnightUtc.AddSeconds(-1), OrderStatuses.Pending),
            MakeOrder(14, vietnamMidnightUtc.AddDays(1), OrderStatuses.Pending)
        ]).ToArray();
        db.Orders.AddRange(orders);
        await db.SaveChangesAsync();

        try
        {
            var search = Uri.EscapeDataString($"dang thu huong {marker}");
            using var response = await client.GetAsync($"/Admin/Orders/List?q={search}&status=pending&days=1&page=2");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var list = Assert.IsType<AdminOrderPage>(await response.Content.ReadFromJsonAsync<AdminOrderPage>());
            Assert.Equal(2, list.Page);
            Assert.Equal(2, list.PageCount);
            Assert.Equal(12, list.TotalCount);
            Assert.Equal(12, list.StatusCounts[OrderStatuses.Pending]);
            Assert.Equal(1, list.StatusCounts[OrderStatuses.Completed]);
            Assert.Equal(new[] { pending[1].OrderId, pending[0].OrderId }, list.Orders.Select(order => order.OrderId));

            var oldest = Assert.IsType<AdminOrderPage>(await client.GetFromJsonAsync<AdminOrderPage>(
                $"/Admin/Orders/List?q={search}&days=1&sort=oldest"));
            Assert.Equal(pending[0].OrderId, oldest.Orders[0].OrderId);
            Assert.Equal(13, oldest.TotalCount);
            Assert.Null(oldest.Orders[0].TotalAmount);

            var phone = Assert.IsType<AdminOrderPage>(await client.GetFromJsonAsync<AdminOrderPage>(
                $"/Admin/Orders/List?q={pending[0].Phone}&days=1"));
            Assert.Contains(phone.Orders, order => order.OrderId == pending[0].OrderId);
        }
        finally
        {
            db.Orders.RemoveRange(orders);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Open_order_variant_filter_sums_split_lines_and_all_matching_pages()
    {
        var marker = Guid.NewGuid().ToString("N")[..8];
        var midnight = new DateTime(2048, 6, 17, 17, 0, 0, DateTimeKind.Utc);
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(midnight.AddHours(5))))));
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var variants = await db.ProductVariants.Include(variant => variant.Product)
            .Where(variant => variant.Product.SKU == "CANDLE-LAV-001").OrderBy(variant => variant.VariantId).ToArrayAsync();
        var firstVariantId = variants[0].VariantId;
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var user = new CustomerUser { UserName = $"{marker}@example.test", Email = $"{marker}@example.test", DisplayName = "Test buyer" };
        var campaign = new Promotion { Name = "Split order test " + marker, StartsAt = midnight, CreatedAt = midnight, UpdatedAt = midnight };
        var orders = new List<Order>();

        try
        {
            Assert.True((await users.CreateAsync(user)).Succeeded);
            db.Promotions.Add(campaign);
            await db.SaveChangesAsync();

            Order MakeOrder(int index, DateTime placed, string status, int firstQty, int secondQty = 0, bool split = false, bool sandbox = false)
            {
                var order = new Order
                {
                    CheckoutRequestId = Guid.NewGuid(),
                    OrderCode = $"OPEN-{marker}-{index}",
                    RecipientName = "Đặng Thu Hương " + marker,
                    Phone = "0900099991",
                    ShippingAddress = "Isolated open orders test",
                    OrderDate = placed,
                    CustomerUserId = index is 0 or 18 ? user.Id : null,
                    Status = status,
                    ShippingFee = 0m
                };

                void AddLine(ProductVariant variant, int quantity, bool promoted = false)
                {
                    if (quantity == 0) return;
                    var price = promoted ? 80000m : 100000m;
                    order.Items.Add(new OrderItem
                    {
                        VariantId = variant.VariantId,
                        ProductNameSnapshot = variant.Product.Name,
                        ProductSKUSnapshot = variant.Product.SKU,
                        VariantNameSnapshot = variant.Name,
                        UnitPrice = price,
                        Quantity = quantity,
                        LineTotal = price * quantity,
                        PromotionId = promoted ? campaign.PromotionId : null,
                        PromotionNameSnapshot = promoted ? campaign.Name : null,
                        OriginalUnitPrice = promoted ? 100000m : null
                    });
                }

                AddLine(variants[0], firstQty);
                AddLine(variants[1], secondQty);
                if (split) AddLine(variants[0], 1, promoted: true);
                order.Subtotal = order.Items.Sum(item => item.LineTotal);
                order.TotalAmount = order.Subtotal;
                if (sandbox)
                {
                    order.PaymentMethod = OrderPaymentMethods.ZaloPay;
                    order.ShippingMethodCode = "standard";
                    order.ShippingMethodName = "Giao tiêu chuẩn";
                    order.RecipientEmail = "sandbox@example.test";
                }
                return order;
            }

            orders.AddRange(Enumerable.Range(0, 12).Select(index =>
                MakeOrder(index, midnight.AddMinutes(index), OrderStatuses.Pending, 2, index == 0 ? 3 : 0, split: index == 0)));
            orders.AddRange(
            [
                MakeOrder(12, midnight.AddDays(-1), OrderStatuses.Pending, 7),
                MakeOrder(13, midnight.AddMinutes(13), OrderStatuses.Processing, 4),
                MakeOrder(14, midnight.AddMinutes(14), OrderStatuses.Processing, 4),
                MakeOrder(15, midnight.AddMinutes(15), OrderStatuses.Shipping, 5),
                MakeOrder(16, midnight.AddMinutes(16), OrderStatuses.Completed, 80),
                MakeOrder(17, midnight.AddMinutes(17), OrderStatuses.Cancelled, 90),
                MakeOrder(18, midnight.AddMinutes(18), OrderStatuses.Pending, 100, sandbox: true),
                MakeOrder(19, midnight.AddMinutes(19), OrderStatuses.Pending, 0, 9)
            ]);
            db.Orders.AddRange(orders);
            await db.SaveChangesAsync();

            var url = $"/Admin/Orders/List?q={marker}&status=open";
            var allOpen = await client.GetFromJsonAsync<AdminOrderPage>(url);
            Assert.NotNull(allOpen);
            Assert.Equal(17, allOpen.TotalCount);
            Assert.Equal(57L, allOpen.Summary!.TotalQuantity);
            Assert.All(allOpen.Orders, order =>
            {
                Assert.Contains(order.Status, OrderStatuses.Open);
                Assert.Equal(OrderPaymentMethods.Cod, order.PaymentMethod);
            });

            var variantUrl = url + $"&variantId={firstVariantId}&sort=oldest";
            var page = await client.GetFromJsonAsync<AdminOrderPage>(variantUrl);
            Assert.NotNull(page);
            Assert.Equal(16, page.TotalCount);
            Assert.Equal(2, page.PageCount);
            Assert.Equal(13, page.StatusCounts[OrderStatuses.Pending]);
            Assert.Equal(2, page.StatusCounts[OrderStatuses.Processing]);
            Assert.Equal(1, page.StatusCounts[OrderStatuses.Shipping]);
            Assert.Equal(1, page.StatusCounts[OrderStatuses.Completed]);
            Assert.Equal(10, page.Orders.Select(order => order.OrderId).Distinct().Count());
            Assert.Equal(orders[12].OrderId, page.Orders[0].OrderId);
            Assert.Equal(orders[0].OrderId, page.Orders[1].OrderId);
            Assert.Equal(6, page.Orders[1].ItemCount);
            Assert.Equal(3L, page.Orders[1].VariantQuantity);
            Assert.Equal(firstVariantId, page.Variant!.VariantId);
            Assert.Equal(45L, page.Summary!.VariantQuantity);
            Assert.Equal(48L, page.Summary.TotalQuantity);
            Assert.Equal(32L, page.Summary.VariantStatusQuantities[OrderStatuses.Pending]);
            Assert.Equal(8L, page.Summary.VariantStatusQuantities[OrderStatuses.Processing]);
            Assert.Equal(5L, page.Summary.VariantStatusQuantities[OrderStatuses.Shipping]);

            var next = await client.GetFromJsonAsync<AdminOrderPage>(variantUrl + "&page=2");
            Assert.NotNull(next);
            Assert.Equal(6, next.Orders.Count);
            Assert.Equal(page.Summary.VariantQuantity, next.Summary!.VariantQuantity);
            Assert.Equal(16, page.Orders.Concat(next.Orders).Select(order => order.OrderId).Distinct().Count());

            var currentDay = await client.GetFromJsonAsync<AdminOrderPage>(variantUrl + "&days=1");
            Assert.NotNull(currentDay);
            Assert.Equal(15, currentDay.TotalCount);
            Assert.Equal(38L, currentDay.Summary!.VariantQuantity);

            var drilldown = await client.GetFromJsonAsync<AdminOrderPage>(
                $"/Admin/Orders/List?q={marker}&status=pending&variantId={firstVariantId}&from=analytics");
            Assert.NotNull(drilldown);
            Assert.Equal(13, drilldown.TotalCount);
            Assert.Equal(32L, drilldown.Summary!.VariantQuantity);

            var service = scope.ServiceProvider.GetRequiredService<IAdminOrderQueryService>();
            var customerOrders = await service.GetPageAsync(marker, "open", 0, false, 1, default, user.Id, firstVariantId);
            Assert.Equal(orders[0].OrderId, Assert.Single(customerOrders.Orders).OrderId);
            Assert.Equal(3L, customerOrders.Summary!.VariantQuantity);

            var unknown = await client.GetFromJsonAsync<AdminOrderPage>(url.Replace("status=open", "status=unknown"));
            Assert.NotNull(unknown);
            Assert.Equal(20, unknown.TotalCount);

            var missing = await client.GetFromJsonAsync<AdminOrderPage>(url + "&variantId=999999");
            Assert.NotNull(missing);
            Assert.Empty(missing.Orders);
            Assert.Equal(0, missing.TotalCount);
            Assert.Null(missing.Variant);

            var screen = WebUtility.HtmlDecode(await client.GetStringAsync(
                $"/Admin/Orders?status=open&variantId={firstVariantId}&from=analytics&analyticsDays=7"));
            Assert.Contains("Quay lại Thống kê", screen, StringComparison.Ordinal);
            Assert.Contains("Chưa giao xong", screen, StringComparison.Ordinal);
            Assert.Contains(variants[0].Name, screen, StringComparison.Ordinal);
            Assert.Contains("/Admin/Analytics?days=7", screen, StringComparison.Ordinal);
            var missingScreen = WebUtility.HtmlDecode(await client.GetStringAsync("/Admin/Orders?status=open&variantId=999999"));
            Assert.Contains("Sản phẩm không tồn tại", missingScreen, StringComparison.Ordinal);
        }
        finally
        {
            var ids = orders.Select(order => order.OrderId).ToArray();
            await db.Orders.Where(order => ids.Contains(order.OrderId)).ExecuteDeleteAsync();
            if (campaign.PromotionId > 0)
                await db.Promotions.Where(promotion => promotion.PromotionId == campaign.PromotionId).ExecuteDeleteAsync();
            await db.Users.Where(row => row.Id == user.Id).ExecuteDeleteAsync();
        }
    }

}
