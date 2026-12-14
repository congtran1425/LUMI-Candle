using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Anonymous_storefront_access_is_public_but_cart_and_checkout_require_customer_login()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Home/Products")).StatusCode);
        var product = await client.GetAsync("/Home/ProductDetail/1");
        Assert.Equal(HttpStatusCode.OK, product.StatusCode);
        var productHtml = await product.Content.ReadAsStringAsync();
        Assert.Contains("data-signed-in=\"false\"", productHtml, StringComparison.Ordinal);
        Assert.Contains("returnUrl=%2FHome%2FProductDetail%2F1", productHtml, StringComparison.OrdinalIgnoreCase);

        foreach (var page in new[] { "/Home/Cart", "/Home/Checkout" })
        {
            using var response = await client.GetAsync(page);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/Home/SignIn?", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains(Uri.EscapeDataString(page), response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var ordersBefore = await db.Orders.CountAsync();
        using var catalog = await client.GetAsync("/Home/CheckoutCatalog");
        Assert.Equal(HttpStatusCode.Unauthorized, catalog.StatusCode);
        using var order = await client.PostAsJsonAsync("/Home/Checkout", new
        {
            checkoutRequestId = Guid.NewGuid(), recipientName = "Anonymous", phone = "0900000011",
            shippingAddress = "Anonymous address", items = new[] { new { variantId = 1, quantity = 1 } }
        });
        Assert.Equal(HttpStatusCode.Unauthorized, order.StatusCode);
        Assert.Equal(ordersBefore, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task Signup_return_url_is_local_only_and_survives_signup()
    {
        using var factory = CreateDatabaseFactory();
        using var localClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        await RegisterCustomerAsync(localClient, $"return-local-{Guid.NewGuid():N}@example.com", "/Home/ProductDetail/1");

        using var externalClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        await RegisterCustomerAsync(externalClient, $"return-external-{Guid.NewGuid():N}@example.com", "https://evil.com");
    }

    [Fact]
    public async Task Customer_can_reset_password_with_single_use_identity_email_token()
    {
        var email = $"reset-{Guid.NewGuid():N}@example.com";
        const string oldPassword = "OldStrong123";
        const string newPassword = "NewStrong123";
        var sender = new RecordingPasswordResetEmailSender();
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PasswordReset:PublicOrigin"] = "https://lumi.example"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPasswordResetEmailSender>();
                services.AddSingleton<IPasswordResetEmailSender>(sender);
            });
        });

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
            var user = new CustomerUser { UserName = email, Email = email, DisplayName = "Reset Test" };
            Assert.True((await manager.CreateAsync(user, oldPassword)).Succeeded);
            Assert.True((await manager.AddToRoleAsync(user, CustomerAccountDefaults.Role)).Succeeded);
        }

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var requestPage = await client.GetStringAsync("/Home/RequestPasswordReset");
        var requestToken = ReadAntiforgeryToken(requestPage);
        using var noToken = await client.PostAsync("/Home/RequestPasswordReset",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = email }));
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);

        using var request = await PostWithToken(client, "/Home/RequestPasswordReset", requestToken,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = email }));
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        Assert.Contains("Nếu email bạn nhập thuộc một tài khoản", await request.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(email, sender.Recipient);
        var resetUri = new Uri(sender.ResetUrl!);
        Assert.Equal("lumi.example", resetUri.Host);
        var query = QueryHelpers.ParseQuery(resetUri.Query);
        var resetPage = await client.GetStringAsync(resetUri.PathAndQuery);
        Assert.Contains("Lưu mật khẩu mới", resetPage, StringComparison.Ordinal);
        var resetToken = ReadAntiforgeryToken(resetPage);

        using var reset = await PostWithToken(client, "/Home/ResetPassword", resetToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = query["email"].ToString(),
                ["Token"] = query["token"].ToString(),
                ["Password"] = newPassword,
                ["ConfirmPassword"] = newPassword
            }));
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal("/Home/SignIn", reset.Headers.Location!.ToString());

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
            var user = await manager.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.False(await manager.CheckPasswordAsync(user!, oldPassword));
            Assert.True(await manager.CheckPasswordAsync(user!, newPassword));
            Assert.False(await manager.VerifyUserTokenAsync(user!, TokenOptions.DefaultProvider, "ResetPassword", query["token"].ToString()));
        }

        var unknownToken = ReadAntiforgeryToken(await client.GetStringAsync("/Home/RequestPasswordReset"));
        using var unknown = await PostWithToken(client, "/Home/RequestPasswordReset", unknownToken,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = $"unknown-{Guid.NewGuid():N}@example.com" }));
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Contains("Nếu email bạn nhập thuộc một tài khoản", await unknown.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var invalidLink = await client.GetAsync(QueryHelpers.AddQueryString("/Home/ResetPassword", new Dictionary<string, string?>
        {
            ["email"] = email,
            ["token"] = "invalid-token"
        }));
        Assert.Equal(HttpStatusCode.OK, invalidLink.StatusCode);
        Assert.Contains("Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn", await invalidLink.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Simultaneous_customer_registrations_use_the_migrated_role()
    {
        using var factory = CreateDatabaseFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var normalizedRole = CustomerAccountDefaults.Role.ToUpperInvariant();
        var roleId = await db.Roles
            .Where(role => role.NormalizedName == normalizedRole)
            .Select(role => role.Id)
            .SingleAsync();

        const int customerCount = 4;
        const string password = "StrongPass123";
        var emailPrefix = $"concurrent-{Guid.NewGuid():N}-";
        var createClients = Enumerable.Range(0, customerCount).Select(async index =>
        {
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true
            });
            var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/SignUp"));
            using var registration = await PostWithToken(client, "/Home/SignUp", token,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Name"] = $"Customer {index}",
                    ["Email"] = $"{emailPrefix}{index}@example.com",
                    ["Password"] = password,
                    ["ConfirmPassword"] = password
                }));
            Assert.Equal(HttpStatusCode.Redirect, registration.StatusCode);
        });
        await Task.WhenAll(createClients);

        var assignedCustomers = await db.Users
            .Join(db.UserRoles, user => user.Id, userRole => userRole.UserId, (user, userRole) => new { user.Email, userRole.RoleId })
            .CountAsync(customer => customer.RoleId == roleId && customer.Email!.StartsWith(emailPrefix));
        Assert.Equal(customerCount, assignedCustomers);
    }

    [Fact]
    public async Task Customer_identity_registration_login_restart_and_logout_work()
    {
        var email = $"identity-{Guid.NewGuid():N}@example.com";
        const string password = "StrongPass123";
        string userId;

        using (var firstFactory = CreateDatabaseFactory())
        using (var firstClient = firstFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        }))
        {
            var anonymousProfile = await firstClient.GetAsync("/Home/Profile");
            Assert.Equal(HttpStatusCode.Redirect, anonymousProfile.StatusCode);
            Assert.Contains("/Home/SignIn", anonymousProfile.Headers.Location!.ToString(), StringComparison.Ordinal);

            var signUpPage = await firstClient.GetAsync("/Home/SignUp");
            var signUpToken = ReadAntiforgeryToken(await signUpPage.Content.ReadAsStringAsync());
            using var missingAntiforgery = await firstClient.PostAsync("/Home/SignUp",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Name"] = "Rejected Customer",
                    ["Email"] = email,
                    ["Password"] = password,
                    ["ConfirmPassword"] = password
                }));
            Assert.Equal(HttpStatusCode.BadRequest, missingAntiforgery.StatusCode);
            using var registration = await PostWithToken(firstClient, "/Home/SignUp", signUpToken,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Name"] = "Identity Test Customer",
                    ["Email"] = email,
                    ["Password"] = password,
                    ["ConfirmPassword"] = password
                }));
            Assert.True(registration.StatusCode == HttpStatusCode.Redirect,
                $"Registration returned {(int)registration.StatusCode}: {await registration.Content.ReadAsStringAsync()}");

            var profile = await firstClient.GetAsync("/Home/Profile");
            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
            var signOutToken = ReadAntiforgeryToken(await profile.Content.ReadAsStringAsync());
            var signedInSignUpPage = await firstClient.GetAsync("/Home/SignUp");
            var signedInToken = ReadAntiforgeryToken(await signedInSignUpPage.Content.ReadAsStringAsync());

            await using var scope = firstFactory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(x => x.Email == email);
            userId = user.Id;
            Assert.False(string.IsNullOrWhiteSpace(user.PasswordHash));
            Assert.NotEqual(password, user.PasswordHash);
            Assert.True(await db.UserRoles.AnyAsync(x => x.UserId == user.Id));

            using var duplicate = await PostWithToken(firstClient, "/Home/SignUp", signedInToken,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Name"] = "Another Customer",
                    ["Email"] = email.ToUpperInvariant(),
                    ["Password"] = password,
                    ["ConfirmPassword"] = password
                }));
            Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
            var duplicateHtml = WebUtility.HtmlDecode(await duplicate.Content.ReadAsStringAsync());
            Assert.Contains("Email này đã được đăng ký.", duplicateHtml, StringComparison.Ordinal);
            Assert.DoesNotContain(password, duplicateHtml, StringComparison.Ordinal);

            using var invalid = await PostWithToken(firstClient, "/Home/SignUp", signedInToken,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Name"] = "",
                    ["Email"] = "not-an-email",
                    ["Password"] = "short",
                    ["ConfirmPassword"] = "different"
                }));
            Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
            var invalidHtml = WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync());
            Assert.Contains(">Vui lòng nhập họ và tên.</span>", invalidHtml, StringComparison.Ordinal);
            Assert.Contains(">Vui lòng nhập địa chỉ email hợp lệ.</span>", invalidHtml, StringComparison.Ordinal);
            Assert.Contains(">Mật khẩu phải có ít nhất 6 ký tự.</span>", invalidHtml, StringComparison.Ordinal);
            Assert.Contains(">Mật khẩu xác nhận không khớp.</span>", invalidHtml, StringComparison.Ordinal);
            Assert.DoesNotContain("value=\"short\"", invalidHtml, StringComparison.Ordinal);

            using var signOut = await PostWithToken(firstClient, "/Home/SignOut", signOutToken);
            Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await firstClient.GetAsync("/Home/Profile")).StatusCode);
        }

        // A fresh WebApplicationFactory models a restarted app: the account is read back from SQL Server.
        using var restartedFactory = CreateDatabaseFactory();
        using var restartedClient = restartedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var signInPage = await restartedClient.GetAsync("/Home/SignIn?returnUrl=https%3A%2F%2Fevil.example");
        var signInToken = ReadAntiforgeryToken(await signInPage.Content.ReadAsStringAsync());
        using var wrongPassword = await PostWithToken(restartedClient, "/Home/SignIn", signInToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = "WrongPass123"
            }));
        Assert.Equal(HttpStatusCode.OK, wrongPassword.StatusCode);
        var wrongPasswordHtml = WebUtility.HtmlDecode(await wrongPassword.Content.ReadAsStringAsync());
        Assert.Contains("Email hoặc mật khẩu không đúng.", wrongPasswordHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("WrongPass123", wrongPasswordHtml, StringComparison.Ordinal);

        using var signIn = await PostWithToken(restartedClient, "/Home/SignIn", signInToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email.ToUpperInvariant(),
                ["Password"] = password,
                ["ReturnUrl"] = "https://evil.example"
            }));
        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        Assert.True(signIn.Headers.Location!.IsAbsoluteUri is false);
        Assert.Equal(HttpStatusCode.OK, (await restartedClient.GetAsync("/Home/Profile")).StatusCode);
        await using var verifyScope = restartedFactory.Services.CreateAsyncScope();
        var persistedUser = await verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Users.SingleAsync(x => x.Id == userId);
        Assert.Equal(email, persistedUser.Email);
    }

    [Fact]
    public async Task Customer_catalog_checkout_and_admin_order_lifecycle_share_the_database()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

        string sku = $"WEB-E2E-{Guid.NewGuid():N}"[..22].ToUpperInvariant();
        int productId;
        int variantId;
        const int initialStock = 7;
        const decimal unitPrice = 76543;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var catalog = scope.ServiceProvider.GetRequiredService<ICatalogService>();
            var product = await catalog.CreateProductAsync(new NewProduct(
                1, 1, sku, "Web integration candle", "Customer/Admin flow test product", "Top", "Heart", "Base", "/images/products/defaults/CANDLE-LAV-001.png",
                [new NewVariant("Web E2E variant", unitPrice, initialStock)]));
            productId = product.ProductId;
            variantId = product.Variants.Single().VariantId;
        }

        var catalogResponse = await client.GetAsync("/Home/Products");
        Assert.Equal(HttpStatusCode.OK, catalogResponse.StatusCode);
        Assert.Contains(sku, await catalogResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var detailResponse = await client.GetAsync($"/Home/ProductDetail/{productId}");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detailHtml = await detailResponse.Content.ReadAsStringAsync();
        Assert.Contains($"data-variant-id=\"{variantId}\"", detailHtml, StringComparison.Ordinal);
        Assert.Contains($"data-stock=\"{initialStock}\"", detailHtml, StringComparison.Ordinal);
        Assert.Contains("76.543", detailHtml, StringComparison.Ordinal);
        Assert.Contains("data-signed-in=\"false\"", detailHtml, StringComparison.Ordinal);
        Assert.Contains($"returnUrl=%2FHome%2FProductDetail%2F{productId}", detailHtml, StringComparison.OrdinalIgnoreCase);

        await RegisterCustomerAsync(client, $"checkout-{Guid.NewGuid():N}@example.com");
        detailResponse = await client.GetAsync($"/Home/ProductDetail/{productId}");
        Assert.Contains("data-signed-in=\"true\"", await detailResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var checkoutPage = await client.GetAsync("/Home/Checkout");
        Assert.Equal(HttpStatusCode.OK, checkoutPage.StatusCode);
        var checkoutToken = ReadAntiforgeryToken(await checkoutPage.Content.ReadAsStringAsync());
        var requestId = Guid.NewGuid();
        using var checkoutRequest = new HttpRequestMessage(HttpMethod.Post, "/Home/Checkout")
        {
            Content = JsonContent.Create(new
            {
                checkoutRequestId = requestId,
                recipientName = "Web Flow Buyer",
                phone = "0900000011",
                shippingAddress = "Web integration test address",
                items = new[] { new { variantId, quantity = 2 } }
            })
        };
        checkoutRequest.Headers.Add("RequestVerificationToken", checkoutToken);
        var checkoutResponse = await client.SendAsync(checkoutRequest);
        Assert.Equal(HttpStatusCode.OK, checkoutResponse.StatusCode);
        using var checkoutJson = JsonDocument.Parse(await checkoutResponse.Content.ReadAsStringAsync());
        var orderId = checkoutJson.RootElement.GetProperty("orderId").GetInt32();
        var orderCode = checkoutJson.RootElement.GetProperty("orderCode").GetString();
        Assert.Equal(unitPrice * 2, checkoutJson.RootElement.GetProperty("subtotal").GetDecimal());
        Assert.Equal(JsonValueKind.Null, checkoutJson.RootElement.GetProperty("shippingFee").ValueKind);
        Assert.Equal(JsonValueKind.Null, checkoutJson.RootElement.GetProperty("totalAmount").ValueKind);

        var adminPage = await client.GetAsync("/Admin/Orders");
        Assert.Equal(HttpStatusCode.OK, adminPage.StatusCode);
        var adminToken = ReadAntiforgeryToken(await adminPage.Content.ReadAsStringAsync());
        var listResponse = await client.GetAsync("/Admin/Orders/Data");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        using (var listJson = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync()))
        {
            Assert.Contains(listJson.RootElement.EnumerateArray(), row => row.GetProperty("orderId").GetInt32() == orderId);
        }

        var detailResponseAdmin = await client.GetAsync($"/Admin/Orders/{orderId}");
        Assert.Equal(HttpStatusCode.OK, detailResponseAdmin.StatusCode);
        using (var detailJson = JsonDocument.Parse(await detailResponseAdmin.Content.ReadAsStringAsync()))
        {
            var detail = detailJson.RootElement;
            Assert.Equal(orderCode, detail.GetProperty("orderCode").GetString());
            Assert.Equal("Web Flow Buyer", detail.GetProperty("recipientName").GetString());
            Assert.Equal(sku, detail.GetProperty("items")[0].GetProperty("productSKU").GetString());
            Assert.Equal("Web E2E variant", detail.GetProperty("items")[0].GetProperty("variantName").GetString());
        }

        var confirmResponse = await PostWithToken(client, $"/Admin/Orders/{orderId}/confirm", adminToken,
            JsonContent.Create(new { shippingFee = 12000 }));
        Assert.Equal(HttpStatusCode.NoContent, confirmResponse.StatusCode);
        var confirmedResponse = await client.GetAsync($"/Admin/Orders/{orderId}");
        using (var confirmedJson = JsonDocument.Parse(await confirmedResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal("processing", confirmedJson.RootElement.GetProperty("status").GetString());
            Assert.Equal(12000, confirmedJson.RootElement.GetProperty("shippingFee").GetDecimal());
            Assert.Equal(unitPrice * 2 + 12000, confirmedJson.RootElement.GetProperty("totalAmount").GetDecimal());
        }

        var cancelResponse = await PostWithToken(client, $"/Admin/Orders/{orderId}/cancel", adminToken);
        Assert.Equal(HttpStatusCode.NoContent, cancelResponse.StatusCode);
        var cancelledResponse = await client.GetAsync($"/Admin/Orders/{orderId}");
        using (var cancelledJson = JsonDocument.Parse(await cancelledResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal("cancelled", cancelledJson.RootElement.GetProperty("status").GetString());
            Assert.Equal(12000, cancelledJson.RootElement.GetProperty("shippingFee").GetDecimal());
        }

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(initialStock, await db.ProductVariants.Where(x => x.VariantId == variantId).Select(x => x.Stock).SingleAsync());
        Assert.Equal(3, await db.OrderStatusHistories.CountAsync(x => x.OrderId == orderId));

        using var demoFactory = CreateDemoFactory();
        using var demoClient = demoFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var demoCatalog = await demoClient.GetAsync("/Home/Products");
        Assert.Equal(HttpStatusCode.OK, demoCatalog.StatusCode);
        Assert.Contains("CANDLE-LAV-001", await demoCatalog.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await RegisterCustomerAsync(demoClient, $"demo-checkout-{Guid.NewGuid():N}@example.com");
        var demoCheckout = await demoClient.GetAsync("/Home/Checkout");
        Assert.Contains("data-database-checkout=\"false\"", await demoCheckout.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var demoOrders = await demoClient.GetAsync("/Admin/Orders");
        var demoOrdersHtml = await demoOrders.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, demoOrders.StatusCode);
        Assert.Contains("/js/admin/orders.js", demoOrdersHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("/js/admin/orders-database.js", demoOrdersHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_uses_the_same_catalog_as_product_detail()
    {
        using var database = CreateDatabaseFactory();
        using var client = database.CreateClient();
        using var demo = CreateDemoFactory();
        using var demoClient = demo.CreateClient();

        // The same gift set has different IDs in the sample catalog and the migrated database.
        foreach (var storefront in new[] { client, demoClient })
        {
            var results = await storefront.GetStringAsync("/Home/Search?q=CANDLE-GFT-010");
            var link = Regex.Match(results, "href=\"(/Home/ProductDetail/[0-9]+)\"");
            Assert.True(link.Success);
            var detail = await storefront.GetStringAsync(link.Groups[1].Value);
            Assert.Contains("data-product-sku=\"CANDLE-GFT-010\"", detail, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Search_handles_blank_queries_and_unaccented_Vietnamese_in_the_demo_catalog()
    {
        using var demo = CreateDemoFactory();
        using var client = demo.CreateClient();
        var start = await client.GetStringAsync("/Home/Search?q=%20%20");
        Assert.Contains("id=\"search-start-title\"", start, StringComparison.Ordinal);
        Assert.Contains("href=\"/Home/Search\"", start, StringComparison.Ordinal);
        Assert.Contains("href=\"/Home/Profile\"", start, StringComparison.Ordinal);
        Assert.Contains("href=\"/Home/Cart\"", start, StringComparison.Ordinal);

        var results = await client.GetStringAsync("/Home/Search?q=%20HOA%20hong%20");
        Assert.Contains("value=\"HOA hong\"", results, StringComparison.Ordinal);
        Assert.Contains("Velvet Damask Rose", results, StringComparison.Ordinal);
        Assert.DoesNotContain("Saigon Morning Espresso", results, StringComparison.Ordinal);
        var wood = await client.GetStringAsync("/Home/Search?q=go%20dan%20huong");
        Assert.Contains("Zen Sandalwood", wood, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_cards_open_product_details_and_keep_stopped_products_accessible_only_to_admin()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        const string list = "/Admin/Products";
        var token = ReadAntiforgeryToken(await client.GetStringAsync(list));
        var input = new
        {
            sku = $"CARDS-{Guid.NewGuid():N}", name = "Test candle", categoryId = 1, scentGroupId = 1,
            description = "Nến thơm thử nghiệm", notes = new { top = "Cam", heart = "Hoa hồng", @base = "Gỗ đàn hương" },
            variants = new[]
            {
                new { name = "Large", imagePath = "/images/products/defaults/CANDLE-LAV-001.png", price = "132000", stock = 7, isActive = true },
                new { name = "Small", imagePath = "/images/products/defaults/CANDLE-LAV-001.png", price = "91000", stock = 2, isActive = true },
                new { name = "Old", imagePath = "/images/products/defaults/CANDLE-LAV-001.png", price = "10000", stock = 1, isActive = false }
            }
        };
        using var create = await PostWithToken(client, $"{list}/Data", token, JsonContent.Create(input));
        create.EnsureSuccessStatusCode();
        var product = (await create.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
        var link = $"{list}/{product.Id}";
        var cards = WebUtility.HtmlDecode(await client.GetStringAsync(list));
        Assert.Contains($"href=\"{link}\"", cards);
        Assert.Contains("Từ 91.000đ", cards);
        Assert.DoesNotContain("<table", cards);

        var detail = WebUtility.HtmlDecode(await client.GetStringAsync(link));
        Assert.Contains(input.description, detail);
        Assert.Contains(input.notes.heart, detail);
        Assert.Contains("Tồn kho: 2", detail);
        Assert.Contains("id=\"product-edit\"", detail);
        Assert.DoesNotContain("id=\"detail-add\"", detail);
        Assert.DoesNotContain("/Home/Cart", detail);
        foreach (var variant in product.Variants)
            Assert.Contains($"data-variant-id=\"{variant.Id}\"", detail);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{list}/-1")).StatusCode);

        var update = new
        {
            input.sku, input.name, input.categoryId, input.scentGroupId, input.description, product.UpdatedAt,
            notes = new { top = "Quýt", heart = "Oải hương", @base = "Vani" },
            variants = new[] { new { name = "Mini", imagePath = "/images/products/defaults/CANDLE-LAV-001.png",
                isCover = true, price = "79000", stock = 4 } }
        };
        using var edit = await PostWithToken(client, $"{list}/Data/{product.Id}", token, JsonContent.Create(update), HttpMethod.Put);
        edit.EnsureSuccessStatusCode();
        var updated = (await edit.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
        var publicLink = $"/Home/ProductDetail/{product.Id}";
        foreach (var url in new[] { link, publicLink })
        {
            var html = WebUtility.HtmlDecode(await client.GetStringAsync(url));
            Assert.Contains("79.000đ", html);
            Assert.Contains(update.notes.heart, html);
        }

        using var stop = await PostWithToken(client, $"{list}/Data/{product.Id}/Stop", token,
            JsonContent.Create(new { updated.UpdatedAt }));
        stop.EnsureSuccessStatusCode();
        Assert.Contains($"href=\"{link}\"", await client.GetStringAsync(list));
        Assert.Contains("id=\"product-edit\"", await client.GetStringAsync(link));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(publicLink)).StatusCode);
    }

    [Fact]
    public async Task Admin_product_api_updates_the_storefront_and_rejects_stale_inventory()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        await RegisterCustomerAsync(client, $"admin-flow-{Guid.NewGuid():N}@example.com");
        const string url = "/Admin/Products/Data";
        var adminToken = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Products"));
        var checkoutToken = ReadAntiforgeryToken(await client.GetStringAsync("/Home/Checkout"));
        var sku = $"WEB-ADMIN-{Guid.NewGuid():N}";
        const string originalName = "Web Admin candle";
        const decimal originalPrice = 72000;

        var emptyProduct = new { sku, name = originalName, categoryId = 1, scentGroupId = 1, variants = Array.Empty<object>() };
        using var empty = await PostWithToken(client, url, adminToken, JsonContent.Create(emptyProduct));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        var create = new
        {
            sku, name = originalName, categoryId = 1, scentGroupId = 1,
            variants = new[] { new { name = "Original variant", imagePath = "/images/products/defaults/CANDLE-LAV-001.png", price = "72000", stock = 5 } }
        };
        using var unauthorizedWrite = await client.PostAsJsonAsync(url, create);
        Assert.Equal(HttpStatusCode.BadRequest, unauthorizedWrite.StatusCode);
        using var createdResponse = await PostWithToken(client, url, adminToken, JsonContent.Create(create));
        createdResponse.EnsureSuccessStatusCode();
        var created = (await createdResponse.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
        var savedVariant = Assert.Single(created.Variants);
        Assert.Equal(8, savedVariant.RowVersion.Length);
        Assert.Contains(sku, await client.GetStringAsync("/Home/Products"), StringComparison.Ordinal);
        var publicDetail = await client.GetStringAsync($"/Home/ProductDetail/{created.Id}");
        Assert.Contains($"data-variant-id=\"{savedVariant.Id}\"", publicDetail, StringComparison.Ordinal);
        Assert.Contains("/images/products/defaults/CANDLE-LAV-001.png", publicDetail, StringComparison.Ordinal);

        using var duplicate = await PostWithToken(client, url, adminToken, JsonContent.Create(create));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var checkout = new
        {
            checkoutRequestId = Guid.NewGuid(),
            recipientName = "Web Admin Test Buyer",
            phone = "0900000022",
            shippingAddress = "Disposable database integration address",
            items = new[] { new { variantId = savedVariant.Id, quantity = 2, expectedUnitPrice = "72000" } }
        };
        using var ordered = await PostWithToken(client, "/Home/Checkout", checkoutToken, JsonContent.Create(checkout));
        ordered.EnsureSuccessStatusCode();
        using var orderJson = JsonDocument.Parse(await ordered.Content.ReadAsStringAsync());
        var orderId = orderJson.RootElement.GetProperty("orderId").GetInt32();

        var edit = new
        {
            sku, name = "Renamed candle", categoryId = 1, scentGroupId = 1, updatedAt = created.UpdatedAt,
            variants = new[] { new { id = savedVariant.Id, savedVariant.Name, price = savedVariant.Price, stock = 8, savedVariant.RowVersion } }
        };
        var productUrl = $"{url}/{created.Id}";
        using var stale = await PostWithToken(client, productUrl, adminToken, JsonContent.Create(edit), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var afterCheckout = (await client.GetFromJsonAsync<AdminCatalog>(url))!.Products.Single(x => x.Id == created.Id);
        var current = Assert.Single(afterCheckout.Variants);
        Assert.Equal(originalName, afterCheckout.Name);
        Assert.Equal(3, current.Stock);
        Assert.False(savedVariant.RowVersion.SequenceEqual(current.RowVersion));

        var priceEdit = new
        {
            edit.sku, edit.name, edit.categoryId, edit.scentGroupId, afterCheckout.UpdatedAt,
            variants = new[] { new { id = current.Id, current.Name, price = "83000", current.RowVersion } }
        };
        using var updatedResponse = await PostWithToken(client, productUrl, adminToken, JsonContent.Create(priceEdit), HttpMethod.Put);
        updatedResponse.EnsureSuccessStatusCode();
        var updated = (await updatedResponse.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
        Assert.Equal(3, Assert.Single(updated.Variants).Stock);
        var searchUrl = $"/Home/Search?q={sku}";
        var searchResults = await client.GetStringAsync(searchUrl);
        Assert.Contains($"href=\"/Home/ProductDetail/{created.Id}\"", searchResults, StringComparison.Ordinal);
        Assert.Contains("Renamed candle", searchResults, StringComparison.Ordinal);
        Assert.Contains("83.000", searchResults, StringComparison.Ordinal);
        using (var catalog = JsonDocument.Parse(await client.GetStringAsync("/Home/CheckoutCatalog")))
        {
            var quotedProduct = catalog.RootElement.EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == created.Id);
            Assert.Equal("83000", quotedProduct.GetProperty("variants")[0].GetProperty("price").GetString());
        }

        using var oldQuote = await PostWithToken(client, "/Home/Checkout", checkoutToken,
            JsonContent.Create(checkout with { checkoutRequestId = Guid.NewGuid() }));
        Assert.Equal(HttpStatusCode.Conflict, oldQuote.StatusCode);
        using (var conflict = JsonDocument.Parse(await oldQuote.Content.ReadAsStringAsync()))
            Assert.Equal("price_changed", conflict.RootElement.GetProperty("code").GetString());

        var previousBrowserItems = new[] { new { variantId = savedVariant.Id, quantity = 2 } };
        using var replay = await PostWithToken(client, "/Home/Checkout", checkoutToken,
            JsonContent.Create(new { checkout.checkoutRequestId, checkout.recipientName, checkout.phone,
                checkout.shippingAddress, items = previousBrowserItems, replayOnly = true }));
        replay.EnsureSuccessStatusCode();
        using (var replayJson = JsonDocument.Parse(await replay.Content.ReadAsStringAsync()))
            Assert.Equal(orderId, replayJson.RootElement.GetProperty("orderId").GetInt32());

        using var noPreviousOrder = await PostWithToken(client, "/Home/Checkout", checkoutToken,
            JsonContent.Create(new { checkoutRequestId = Guid.NewGuid(), checkout.recipientName, checkout.phone,
                checkout.shippingAddress, items = previousBrowserItems, replayOnly = true }));
        Assert.Equal(HttpStatusCode.Conflict, noPreviousOrder.StatusCode);
        using (var conflict = JsonDocument.Parse(await noPreviousOrder.Content.ReadAsStringAsync()))
            Assert.Equal("checkout_not_found", conflict.RootElement.GetProperty("code").GetString());

        using var stopped = await PostWithToken(client, productUrl + "/Stop", adminToken,
            JsonContent.Create(new { updated.UpdatedAt }));
        stopped.EnsureSuccessStatusCode();
        Assert.False((await stopped.Content.ReadFromJsonAsync<AdminCatalogProduct>())!.IsActive);
        Assert.Contains("id=\"search-empty-title\"", await client.GetStringAsync(searchUrl), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Home/ProductDetail/{created.Id}")).StatusCode);
        using var unavailable = await PostWithToken(client, "/Home/Checkout", checkoutToken,
            JsonContent.Create(checkout with { checkoutRequestId = Guid.NewGuid() }));
        Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);

        using var cancelled = await PostWithToken(client, $"/Admin/Orders/{orderId}/cancel", adminToken);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        var afterCancel = (await client.GetFromJsonAsync<AdminCatalog>(url))!.Products.Single(x => x.Id == created.Id);
        Assert.Equal(5, Assert.Single(afterCancel.Variants).Stock);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var snapshot = await db.OrderItems.Where(x => x.OrderId == orderId).SingleAsync();
        Assert.Equal(originalName, snapshot.ProductNameSnapshot);
        Assert.Equal(originalPrice, snapshot.UnitPrice);
    }

    private static WebApplicationFactory<global::Program> CreateDemoFactory() =>
        new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:UseCustomerCatalog"] = "false",
                ["Database:UseCustomerCheckout"] = "false",
                ["Database:UseAdminOrders"] = "false",
                ["Admin:RequireAuthentication"] = "false"
            }));
            builder.ConfigureTestServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
        });

    private static async Task RegisterCustomerAsync(HttpClient client, string email, string? returnUrl = null, string? expectedRedirect = null)
    {
        var signupUrl = returnUrl is null ? "/Home/SignUp" : QueryHelpers.AddQueryString("/Home/SignUp", "returnUrl", returnUrl);
        var page = await client.GetStringAsync(signupUrl);
        var token = ReadAntiforgeryToken(page);
        using var response = await PostWithToken(client, "/Home/SignUp", token,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Name"] = "Integration Customer",
                ["Email"] = email,
                ["Password"] = "StrongPass123",
                ["ConfirmPassword"] = "StrongPass123",
                ["ReturnUrl"] = returnUrl ?? string.Empty
            }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        if (expectedRedirect is not null)
            Assert.Equal(expectedRedirect, response.Headers.Location!.ToString());
        else if (returnUrl is not null && Uri.TryCreate(returnUrl, UriKind.Absolute, out _))
            Assert.DoesNotContain("evil.com", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        else if (returnUrl is not null)
            Assert.Equal(returnUrl, response.Headers.Location!.ToString());
    }

    private static WebApplicationFactory<global::Program> CreateDatabaseFactory()
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(connectionString), "Set ConnectionStrings__DefaultConnection to the isolated LocalDB E2E database.");
        return new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Database:UseCustomerCatalog"] = "true",
                ["Database:UseCustomerCheckout"] = "true",
                ["Database:UseAdminOrders"] = "true",
                ["Admin:RequireAuthentication"] = "false",
                ["Logging:EventLog:LogLevel:Default"] = "None"
            }));
            builder.ConfigureTestServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
        });
    }

    private sealed class RecordingPasswordResetEmailSender : IPasswordResetEmailSender
    {
        public string? Recipient { get; private set; }
        public string? ResetUrl { get; private set; }

        public Task SendAsync(string recipient, string resetUrl, CancellationToken cancellationToken = default)
        {
            Recipient = recipient;
            ResetUrl = resetUrl;
            return Task.CompletedTask;
        }
    }

    private static string ReadAntiforgeryToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Page did not render an antiforgery token.");
        return match.Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> PostWithToken(
        HttpClient client,
        string url,
        string token,
        HttpContent? content = null,
        HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, url) { Content = content };
        request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }
}
