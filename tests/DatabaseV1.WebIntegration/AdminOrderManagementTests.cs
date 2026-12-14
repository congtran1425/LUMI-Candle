using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.TestHost;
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
}
