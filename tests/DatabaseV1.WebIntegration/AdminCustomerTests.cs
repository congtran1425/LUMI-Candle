using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Customers;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    private const string CustomerAdminTestPassword = "LumiOnlyTest123";

    [Fact]
    public async Task Admin_customer_directory_pages_searches_masks_and_counts_its_own_real_orders()
    {
        using var factory = CreateCustomerDirectoryFactory();
        using var admin = CustomerDirectoryClient(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var marker = Guid.NewGuid().ToString("N")[..8];
        var adminUser = await CreateDirectoryAdminAsync(scope.ServiceProvider, marker);
        var now = PostgreSqlTimestamp(DateTime.UtcNow.AddSeconds(-5));
        var buyer = await CreateDirectoryCustomerAsync(users, marker, "buyer", now.AddDays(-90));
        var locked = await CreateDirectoryCustomerAsync(users, marker, "locked", now.AddDays(-5));
        var created = new List<CustomerUser> { adminUser, buyer, locked };
        var orderIds = new List<int>();
        try
        {
            // A dual-role account belongs to the administration boundary.
            Assert.True((await users.AddToRoleAsync(adminUser, CustomerAccountDefaults.Role)).Succeeded);
            locked.LockedAt = now;
            locked.LockReason = "Kiểm thử khóa";
            Assert.True((await users.UpdateAsync(locked)).Succeeded);
            var phone = "09" + Random.Shared.NextInt64(10000000, 99999999).ToString();
            db.CustomerProfiles.Add(new CustomerProfile
            {
                UserId = buyer.Id, FullName = $"Đặng Thu Hà {marker}", Phone = phone, PhoneNormalized = phone,
                ShippingAddress = "Địa chỉ kiểm thử"
            });

            for (var n = 0; n < 20; n++)
                created.Add(await CreateDirectoryCustomerAsync(users, marker, $"new{n:D2}", now.AddDays(-n)));

            var buyerOrders = Enumerable.Range(0, 6)
                .Select(n => MakeCustomerDirectoryOrder(marker, buyer.Id, phone, now.AddDays(-n),
                    n == 0 ? OrderStatuses.Completed : n == 1 ? OrderStatuses.Cancelled : OrderStatuses.Pending))
                .ToArray();
            var guest = MakeCustomerDirectoryOrder(marker, null, phone, now.AddMinutes(1), OrderStatuses.Completed);
            var sandbox = MakeCustomerDirectoryOrder(marker, buyer.Id, phone, now.AddMinutes(2), OrderStatuses.Completed);
            sandbox.PaymentMethod = OrderPaymentMethods.ZaloPay;
            sandbox.ShippingMethodName = "Tiêu chuẩn";
            sandbox.ShippingMethodCode = "standard";
            sandbox.RecipientEmail = buyer.Email;
            db.Orders.AddRange(buyerOrders.Append(guest).Append(sandbox));
            await db.SaveChangesAsync();
            orderIds.AddRange(buyerOrders.Append(guest).Append(sandbox).Select(order => order.OrderId));

            using var login = await CustomerDirectorySignInAsync(admin, "/Admin/Login", adminUser.Email!);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            var listUrl = "/Admin/Customers/Data";
            var directory = Assert.IsType<AdminCustomerPage>(await admin.GetFromJsonAsync<AdminCustomerPage>(
                $"{listUrl}?q={marker}&sort=spending"));

            Assert.Equal(22, directory.TotalCount);
            Assert.Equal(20, directory.Customers.Count);
            Assert.Equal(2, directory.PageCount);
            Assert.Equal(1, directory.TabCounts["purchased"]);
            Assert.Equal(21, directory.TabCounts["notPurchased"]);
            Assert.Equal(1, directory.TabCounts["locked"]);
            Assert.True(directory.Stats.Total >= 22);
            Assert.True(directory.Stats.NewLast30Days >= 21);
            Assert.DoesNotContain(directory.Customers, customer => customer.Id == adminUser.Id);
            var buyerRow = directory.Customers[0];
            Assert.Equal(buyer.Id, buyerRow.Id);
            Assert.Equal(6, buyerRow.OrderCount);
            Assert.Equal(130_000, buyerRow.TotalSpent);
            Assert.Equal(now, buyerRow.LastOrderDate);
            Assert.Equal($"{phone[..4]} {phone[4..7]} ***", buyerRow.MaskedPhone);

            var next = await admin.GetFromJsonAsync<AdminCustomerPage>($"{listUrl}?q={marker}&sort=spending&page=2");
            Assert.Equal(2, next!.Page);
            Assert.Equal(2, next.Customers.Count);
            var purchasers = await admin.GetFromJsonAsync<AdminCustomerPage>($"{listUrl}?q={marker}&tab=purchased");
            Assert.Equal(buyer.Id, Assert.Single(purchasers!.Customers).Id);
            var notYet = await admin.GetFromJsonAsync<AdminCustomerPage>($"{listUrl}?q={marker}&tab=notPurchased");
            Assert.DoesNotContain(notYet!.Customers, customer => customer.Id == buyer.Id);
            var lockedPage = await admin.GetFromJsonAsync<AdminCustomerPage>($"{listUrl}?q={marker}&tab=locked");
            Assert.Equal(locked.Id, Assert.Single(lockedPage!.Customers).Id);

            foreach (var query in new[] { buyer.Email!, $"Đặng Thu Hà {marker}", $"dang thu ha {marker}", phone.Insert(4, " "), "+84" + phone[1..] })
            {
                var url = $"{listUrl}?q={Uri.EscapeDataString(query)}";
                var payload = await admin.GetStringAsync(url);
                Assert.DoesNotContain(phone, payload, StringComparison.Ordinal);
                var match = JsonSerializer.Deserialize<AdminCustomerPage>(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                Assert.Equal(buyer.Id, Assert.Single(match!.Customers).Id);
            }

            var detailJson = await admin.GetStringAsync($"{listUrl}/{buyer.Id}");
            Assert.DoesNotContain("passwordHash", detailJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("securityStamp", detailJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("concurrencyStamp", detailJson, StringComparison.OrdinalIgnoreCase);
            var detail = JsonSerializer.Deserialize<AdminCustomerDetail>(detailJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.NotNull(detail);
            Assert.Equal(phone, detail.Phone);
            Assert.Equal("Địa chỉ kiểm thử", detail.Address);
            Assert.Equal(1, detail.CompletedCount);
            Assert.Equal(1, detail.CancelledCount);
            Assert.Equal(buyerOrders.Take(5).Select(order => order.OrderId), detail.RecentOrders.Select(order => order.OrderId));

            using var hiddenAdmin = await admin.GetAsync($"{listUrl}/{adminUser.Id}");
            Assert.Equal(HttpStatusCode.NotFound, hiddenAdmin.StatusCode);
            var exactOrders = await admin.GetFromJsonAsync<AdminOrderPage>($"/Admin/Orders/List?customerUserId={buyer.Id}");
            Assert.Equal(6, exactOrders!.TotalCount);
            Assert.DoesNotContain(exactOrders.Orders, order => order.OrderId == guest.OrderId || order.OrderId == sandbox.OrderId);
        }
        finally
        {
            await db.Orders.Where(order => orderIds.Contains(order.OrderId)).ExecuteDeleteAsync();
            var ids = created.Select(user => user.Id).ToArray();
            await db.Users.Where(user => ids.Contains(user.Id)).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Admin_customer_suspension_blocks_login_and_checkout_and_revokes_existing_sessions()
    {
        var clock = new CustomerDirectoryClock(PostgreSqlTimestamp(DateTime.UtcNow));
        using var factory = CreateCustomerDirectoryFactory(clock);
        using var admin = CustomerDirectoryClient(factory);
        using var oldBuyer = CustomerDirectoryClient(factory);
        using var checkoutBuyer = CustomerDirectoryClient(factory);
        using var retryBuyer = CustomerDirectoryClient(factory);
        using var anonymous = CustomerDirectoryClient(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var marker = Guid.NewGuid().ToString("N")[..8];
        var adminUser = await CreateDirectoryAdminAsync(scope.ServiceProvider, marker);
        var buyer = await CreateDirectoryCustomerAsync(users, marker, "buyer", clock.GetUtcNow().UtcDateTime.AddDays(-1), CustomerAdminTestPassword);
        var checkoutRequestId = Guid.NewGuid();
        try
        {
            using var noAdmin = await anonymous.GetAsync("/Admin/Customers/Data");
            Assert.Equal(HttpStatusCode.Redirect, noAdmin.StatusCode);
            Assert.StartsWith("/Admin/Login", noAdmin.Headers.Location!.OriginalString, StringComparison.Ordinal);

            using var adminLogin = await CustomerDirectorySignInAsync(admin, "/Admin/Login", adminUser.Email!);
            Assert.Equal(HttpStatusCode.Redirect, adminLogin.StatusCode);
            using var buyerLogin = await CustomerDirectorySignInAsync(oldBuyer, "/Home/SignIn", buyer.Email!);
            Assert.Equal(HttpStatusCode.Redirect, buyerLogin.StatusCode);
            using var buyerCheckoutLogin = await CustomerDirectorySignInAsync(checkoutBuyer, "/Home/SignIn", buyer.Email!);
            Assert.Equal(HttpStatusCode.Redirect, buyerCheckoutLogin.StatusCode);
            using var forbidden = await oldBuyer.GetAsync("/Admin/Customers/Data");
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

            var stampBefore = await db.Users.Where(user => user.Id == buyer.Id).AsNoTracking().SingleAsync();
            Assert.Equal(clock.GetUtcNow().UtcDateTime, stampBefore.LastSignInAt);
            var lockPath = $"/Admin/Customers/Data/{buyer.Id}/Lock";
            var adminToken = ReadAntiforgeryToken(await admin.GetStringAsync("/Admin/Customers"));
            var checkoutToken = ReadAntiforgeryToken(await checkoutBuyer.GetStringAsync("/Home/Checkout"));
            var lockNote = "Lý do kiểm thử chỉ dành cho Admin";
            using var noToken = await admin.PostAsJsonAsync(lockPath, new { reason = lockNote });
            Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
            using var shortReason = await PostWithToken(admin, lockPath, adminToken, JsonContent.Create(new { reason = "  abc  " }));
            Assert.Equal(HttpStatusCode.BadRequest, shortReason.StatusCode);
            using var protectedAdmin = await PostWithToken(admin, $"/Admin/Customers/Data/{adminUser.Id}/Lock",
                adminToken, JsonContent.Create(new { reason = lockNote }));
            Assert.Equal(HttpStatusCode.BadRequest, protectedAdmin.StatusCode);

            using var suspended = await PostWithToken(admin, lockPath, adminToken, JsonContent.Create(new { reason = " " + lockNote + " " }));
            Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
            var locked = await db.Users.Where(user => user.Id == buyer.Id).AsNoTracking().SingleAsync();
            Assert.Equal(lockNote, locked.LockReason);
            Assert.Equal(DateTimeOffset.MaxValue, locked.LockoutEnd);
            Assert.Equal(adminUser.Id, locked.LockedByUserId);
            Assert.NotEqual(stampBefore.SecurityStamp, locked.SecurityStamp);

            using var checkout = await PostWithToken(checkoutBuyer, "/Home/Checkout", checkoutToken, JsonContent.Create(new
            {
                checkoutRequestId, recipientName = "Khách kiểm thử", phone = "0900009876",
                shippingAddress = "Địa chỉ kiểm thử", items = new[] { new { variantId = 1, quantity = 1 } }
            }));
            Assert.Equal(HttpStatusCode.Forbidden, checkout.StatusCode);
            var checkoutError = await checkout.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("customer_locked", checkoutError.GetProperty("code").GetString());
            Assert.False(await db.Orders.AnyAsync(order => order.CheckoutRequestId == checkoutRequestId));

            // Lockout housekeeping can end a transient Identity lock, but manual suspension remains.
            await db.Users.Where(user => user.Id == buyer.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(user => user.LockoutEnd, (DateTimeOffset?)null));
            using var loginRejected = await CustomerDirectorySignInAsync(retryBuyer, "/Home/SignIn", buyer.Email!);
            Assert.Equal(HttpStatusCode.OK, loginRejected.StatusCode);
            var notice = WebUtility.HtmlDecode(await loginRejected.Content.ReadAsStringAsync());
            Assert.Contains("Tài khoản đã bị tạm khóa. Vui lòng liên hệ LUMI để được hỗ trợ.", notice, StringComparison.Ordinal);
            Assert.DoesNotContain(lockNote, notice, StringComparison.Ordinal);

            clock.Advance(TimeSpan.FromMinutes(2));
            using var obsoleteCookie = await oldBuyer.GetAsync("/Home/Account");
            Assert.Equal(HttpStatusCode.Redirect, obsoleteCookie.StatusCode);
            Assert.Equal("/Home/SignIn", new Uri(oldBuyer.BaseAddress!, obsoleteCookie.Headers.Location!).AbsolutePath);

            using var unlocked = await PostWithToken(admin, $"/Admin/Customers/Data/{buyer.Id}/Unlock", adminToken);
            Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
            using var verified = await CustomerDirectorySignInAsync(retryBuyer, "/Home/SignIn", buyer.Email!);
            Assert.Equal(HttpStatusCode.Redirect, verified.StatusCode);
            var current = await db.Users.Where(user => user.Id == buyer.Id).AsNoTracking().SingleAsync();
            Assert.Null(current.LockedAt);
            Assert.Null(current.LockReason);
            Assert.Null(current.LockedByUserId);
            Assert.Null(current.LockoutEnd);
            Assert.Equal(clock.GetUtcNow().UtcDateTime, current.LastSignInAt);
        }
        finally
        {
            await db.Orders.Where(order => order.CheckoutRequestId == checkoutRequestId).ExecuteDeleteAsync();
            await db.Users.Where(user => user.Id == buyer.Id || user.Id == adminUser.Id).ExecuteDeleteAsync();
        }
    }

    private static WebApplicationFactory<global::Program> CreateCustomerDirectoryFactory(CustomerDirectoryClock? clock = null)
    {
        return CreateDatabaseFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            if (clock is null)
                return;

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.Configure<SecurityStampValidatorOptions>(options => options.TimeProvider = clock);
                services.Configure<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme, options => options.TimeProvider = clock);
            });
        });
    }

    private static HttpClient CustomerDirectoryClient(WebApplicationFactory<global::Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<HttpResponseMessage> CustomerDirectorySignInAsync(HttpClient client, string path, string email)
    {
        var token = ReadAntiforgeryToken(await client.GetStringAsync(path));
        return await PostWithToken(client, path, token, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = CustomerAdminTestPassword
        }));
    }

    private static async Task<CustomerUser> CreateDirectoryAdminAsync(IServiceProvider services, string marker)
    {
        var email = $"admin-directory-{marker}@example.test";
        await services.GetRequiredService<AdminAccountProvisioner>().ProvisionAsync(email, CustomerAdminTestPassword);
        return (await services.GetRequiredService<UserManager<CustomerUser>>().FindByEmailAsync(email))!;
    }

    private static async Task<CustomerUser> CreateDirectoryCustomerAsync(UserManager<CustomerUser> users, string marker,
        string label, DateTime createdAt, string? password = null)
    {
        var email = $"{label}-{marker}@example.test";
        var user = new CustomerUser { Email = email, UserName = email, DisplayName = $"Khách {label} {marker}", CreatedAt = createdAt };
        Assert.True((password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, CustomerAccountDefaults.Role)).Succeeded);
        return user;
    }

    private static Order MakeCustomerDirectoryOrder(string marker, string? customerId, string phone, DateTime date, string status)
    {
        var completed = status == OrderStatuses.Completed;
        return new Order
        {
            OrderCode = $"DIR-{marker}-{Guid.NewGuid():N}",
            CheckoutRequestId = Guid.NewGuid(),
            CustomerUserId = customerId,
            RecipientName = "Người nhận kiểm thử",
            ShippingAddress = "Địa chỉ kiểm thử",
            Phone = phone,
            OrderDate = date,
            Status = status,
            Subtotal = 100_000,
            ShippingFee = completed ? 30_000 : null,
            TotalAmount = completed ? 130_000 : null
        };
    }

    private static DateTime PostgreSqlTimestamp(DateTime value) => value.AddTicks(-(value.Ticks % 10));

    private sealed class CustomerDirectoryClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan time) => now += time;
    }
}
