using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class AdminAuthorizationTests
{
    [Fact]
    public async Task Production_admin_policy_requires_the_admin_role_for_pages_and_apis()
    {
        using var factory = CreateFactory("Production", requireAuthentication: false);
        var customerEmail = $"customer-admin-{Guid.NewGuid():N}@example.com";
        const string customerPassword = "CustomerPass123";
        var adminEmail = $"provisioned-admin-{Guid.NewGuid():N}@example.com";
        const string adminPassword = "AdminPass123";

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
            Assert.True(await roleManager.RoleExistsAsync(CustomerAccountDefaults.Role));

            var users = services.GetRequiredService<UserManager<CustomerUser>>();
            var customer = new CustomerUser
            {
                UserName = customerEmail,
                Email = customerEmail,
                DisplayName = "Regular Customer"
            };
            Assert.True((await users.CreateAsync(customer, customerPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(customer, CustomerAccountDefaults.Role)).Succeeded);

            var provisioner = services.GetRequiredService<AdminAccountProvisioner>();
            Assert.Contains("Created Admin account", await provisioner.ProvisionAsync(adminEmail, adminPassword), StringComparison.Ordinal);
            Assert.Contains("already exists", await provisioner.ProvisionAsync(adminEmail, adminPassword), StringComparison.Ordinal);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => provisioner.ProvisionAsync(customerEmail, "OtherPass123"));

            var provisionedAdmin = await users.FindByEmailAsync(adminEmail);
            Assert.NotNull(provisionedAdmin);
            Assert.NotEqual(adminPassword, provisionedAdmin.PasswordHash);
            Assert.True(await users.IsInRoleAsync(provisionedAdmin, AdminAccessOptions.Role));
            Assert.False(await users.IsInRoleAsync(customer, AdminAccessOptions.Role));
        }

        using var anonymousClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        foreach (var route in new[] { "/Admin/Analytics", "/Admin/Dashboard", "/Admin/Dashboard/Data", "/Admin/Support",
                     "/Admin/Products", "/Admin/Products/1", "/Admin/Products/Images", "/Admin/Products/Data",
                     "/Admin/Orders/Data", "/Admin/Orders/List", "/Admin/Orders/List?status=open&variantId=1",
                     "/Admin/Orders?status=open&variantId=1&from=analytics",
                     "/Admin/Articles", "/Admin/Articles/Create", "/Admin/Articles/1/Edit",
                     "/Admin/Blog/Articles", "/Admin/Blog/Articles/New", "/Admin/Blog/Articles/Data",
                     "/Admin/Blog/Categories/Data", "/Admin/Blog/Comments/Data", "/Admin/Blog/Reactions/Summary" })
        {
            using var response = await anonymousClient.GetAsync(route);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("/Admin/Login", response.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        using var customerClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var customerSignInPage = await customerClient.GetAsync("/Home/SignIn");
        var customerSignInToken = ReadAntiforgeryToken(await customerSignInPage.Content.ReadAsStringAsync());
        using var customerSignIn = await PostWithToken(customerClient, "/Home/SignIn", customerSignInToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = customerEmail,
                ["Password"] = customerPassword
            }));
        Assert.Equal(HttpStatusCode.Redirect, customerSignIn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customerClient.GetAsync("/Home/Profile")).StatusCode);

        foreach (var route in new[] { "/Admin/Analytics", "/Admin/Dashboard", "/Admin/Dashboard/Data", "/Admin/Support",
                     "/Admin/Products", "/Admin/Products/1", "/Admin/Products/Images", "/Admin/Products/Data",
                     "/Admin/Orders/Data", "/Admin/Orders/List", "/Admin/Orders/List?status=open&variantId=1",
                     "/Admin/Orders?status=open&variantId=1&from=analytics",
                     "/Admin/Articles", "/Admin/Articles/Create", "/Admin/Articles/1/Edit",
                     "/Admin/Blog/Articles", "/Admin/Blog/Articles/New", "/Admin/Blog/Articles/Data",
                     "/Admin/Blog/Categories/Data", "/Admin/Blog/Comments/Data", "/Admin/Blog/Reactions/Summary" })
        {
            using var response = await customerClient.GetAsync(route);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        var customerAdminLogin = await customerClient.GetAsync("/Admin/Login");
        var customerAdminToken = ReadAntiforgeryToken(await customerAdminLogin.Content.ReadAsStringAsync());
        using var customerDeniedLogin = await PostWithToken(customerClient, "/Admin/Login", customerAdminToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = customerEmail,
                ["Password"] = customerPassword
            }));
        Assert.Equal(HttpStatusCode.OK, customerDeniedLogin.StatusCode);
        var deniedLoginHtml = WebUtility.HtmlDecode(await customerDeniedLogin.Content.ReadAsStringAsync());
        Assert.Contains("Email hoặc mật khẩu không đúng.", deniedLoginHtml, StringComparison.Ordinal);
        Assert.DoesNotContain(customerPassword, deniedLoginHtml, StringComparison.Ordinal);
        using var customerDeniedProductWrite = await PostWithToken(customerClient, "/Admin/Products/Data", customerAdminToken,
            JsonContent.Create(new { sku = "DENIED-ADMIN-WRITE", name = "Denied", categoryId = 1, scentGroupId = 1,
                variants = new[] { new { name = "Denied variant", price = "10000", stock = 1 } } }));
        Assert.Equal(HttpStatusCode.Forbidden, customerDeniedProductWrite.StatusCode);
        using var deniedImageUpload = await PostWithToken(customerClient, "/Admin/Products/Images", customerAdminToken,
            new MultipartFormDataContent { { new ByteArrayContent([1]), "image", "candle.png" } });
        Assert.Equal(HttpStatusCode.Forbidden, deniedImageUpload.StatusCode);
        using var deniedImageDelete = await PostWithToken(customerClient, $"/Admin/Products/Images/{Guid.NewGuid()}",
            customerAdminToken, method: HttpMethod.Delete);
        Assert.Equal(HttpStatusCode.Forbidden, deniedImageDelete.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customerClient.GetAsync("/Admin/Dashboard")).StatusCode);

        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var loginPage = await adminClient.GetAsync("/Admin/Login?returnUrl=https%3A%2F%2Fevil.example");
        Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
        var adminLoginToken = ReadAntiforgeryToken(await loginPage.Content.ReadAsStringAsync());
        using var adminLogin = await PostWithToken(adminClient, "/Admin/Login", adminLoginToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = adminEmail,
                ["Password"] = adminPassword,
                ["ReturnUrl"] = "https://evil.example"
            }));
        Assert.Equal(HttpStatusCode.Redirect, adminLogin.StatusCode);
        Assert.Contains("/Admin/Analytics", adminLogin.Headers.Location!.ToString(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin/Analytics")).StatusCode);
        using var oldDashboard = await adminClient.GetAsync("/Admin/Dashboard");
        Assert.Equal(HttpStatusCode.Redirect, oldDashboard.StatusCode);
        Assert.Equal("/Admin/Analytics", oldDashboard.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin/Dashboard/Data")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin/Support")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin/Products/Data")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin/Orders/Data")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin/Articles")).StatusCode);
        using var articleWriteWithoutToken = await adminClient.PostAsync("/Admin/Articles/Create",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Title"] = "Bài kiểm thử", ["intent"] = "draft" }));
        Assert.Equal(HttpStatusCode.BadRequest, articleWriteWithoutToken.StatusCode);

        var productPage = await adminClient.GetAsync("/Admin/Products");
        var productToken = ReadAntiforgeryToken(await productPage.Content.ReadAsStringAsync());
        var sku = $"AUTH-{Guid.NewGuid():N}"[..22].ToUpperInvariant();
        using var createProduct = await PostWithToken(adminClient, "/Admin/Products/Data", productToken,
            JsonContent.Create(new
            {
                sku,
                name = "Provisioned Admin Candle",
                categoryId = 1,
                scentGroupId = 1,
                variants = new[] { new { name = "Admin protected variant", imagePath = "/images/products/defaults/CANDLE-LAV-001.png", price = "89000", stock = 3 } }
            }));
        Assert.Equal(HttpStatusCode.OK, createProduct.StatusCode);
        var created = (await createProduct.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
        var variant = Assert.Single(created.Variants);
        Assert.Contains("id=\"product-edit\"", await adminClient.GetStringAsync($"/Admin/Products/{created.Id}"));

        using var updateProduct = await PostWithToken(adminClient, $"/Admin/Products/Data/{created.Id}", productToken,
            JsonContent.Create(new
            {
                sku,
                name = "Updated Admin Candle",
                categoryId = 1,
                scentGroupId = 1,
                updatedAt = created.UpdatedAt,
                variants = new[]
                {
                    new { id = variant.Id, name = variant.Name, price = "93000", stock = variant.Stock,
                        rowVersion = variant.RowVersion }
                }
            }), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, updateProduct.StatusCode);

        int orderId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
            var order = await orders.CreateCodOrderAsync(new CheckoutOrderRequest(
                Guid.NewGuid(), "Admin Authorization Buyer", "0900000099", "Admin authorization integration address",
                [new CheckoutOrderLine(variant.Id, 1)]));
            orderId = order.OrderId;
        }

        var ordersPage = await adminClient.GetAsync("/Admin/Orders");
        var orderToken = ReadAntiforgeryToken(await ordersPage.Content.ReadAsStringAsync());
        using var confirmOrder = await PostWithToken(adminClient, $"/Admin/Orders/{orderId}/confirm", orderToken,
            JsonContent.Create(new { shippingFee = 10000, note = "Admin authorization test" }));
        Assert.Equal(HttpStatusCode.NoContent, confirmOrder.StatusCode);

        var dashboardPage = await adminClient.GetAsync("/Admin/Analytics");
        var logoutToken = ReadAntiforgeryToken(await dashboardPage.Content.ReadAsStringAsync());
        using var logout = await PostWithToken(adminClient, "/Admin/Logout", logoutToken);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await adminClient.GetAsync("/Admin/Dashboard")).StatusCode);

        using var demoFactory = CreateFactory("Development", requireAuthentication: false);
        using var demoClient = demoFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await demoClient.GetAsync("/Admin/Analytics")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await demoClient.GetAsync("/Admin/Login")).StatusCode);

    }

    [Fact]
    public async Task Development_admin_login_returns_to_the_protected_customer_directory()
    {
        using var factory = CreateFactory("Development", requireAuthentication: false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        const string directory = "/Admin/Customers";
        const string password = "AdminDirectoryTest123";
        var email = $"admin-directory-login-{Guid.NewGuid():N}@example.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var provisioner = scope.ServiceProvider.GetRequiredService<AdminAccountProvisioner>();
        await provisioner.ProvisionAsync(email, password);

        using var challenge = await client.GetAsync(directory);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var loginPath = challenge.Headers.Location!.ToString();
        Assert.StartsWith("/Admin/Login?returnUrl=", loginPath, StringComparison.Ordinal);
        using var login = await client.GetAsync(loginPath);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var loginHtml = await login.Content.ReadAsStringAsync();
        Assert.Matches("name=\"ReturnUrl\"[^>]*value=\"/Admin/Customers\"", loginHtml);

        using var signedIn = await PostWithToken(client, "/Admin/Login", ReadAntiforgeryToken(loginHtml),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = password,
                ["ReturnUrl"] = directory
            }));
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal(directory, signedIn.Headers.Location!.ToString());
        var directoryHtml = await client.GetStringAsync(directory);
        Assert.Contains("id=\"customer-list\"", directoryHtml, StringComparison.Ordinal);
        Assert.Contains("/Admin/Logout", directoryHtml, StringComparison.Ordinal);
        using var data = await client.GetAsync(directory + "/Data");
        Assert.Equal(HttpStatusCode.OK, data.StatusCode);

        using var signedOut = await PostWithToken(client, "/Admin/Logout", ReadAntiforgeryToken(directoryHtml));
        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        using var dataAfterSignOut = await client.GetAsync(directory + "/Data");
        Assert.Equal(HttpStatusCode.Redirect, dataAfterSignOut.StatusCode);
        Assert.StartsWith("/Admin/Login?returnUrl=", dataAfterSignOut.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Relax_article_routes_respect_publication_and_encode_article_text()
    {
        using var factory = CreateFactory("Production", requireAuthentication: true);
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var article = new RelaxArticleEntry
        {
            Slug = $"qa-relax-{Guid.NewGuid():N}",
            Title = "Bài viết kiểm thử",
            Category = "Câu chuyện Lumi",
            Excerpt = "Một thử nghiệm hiển thị bài viết.",
            Body = "Đoạn đầu\n\nĐoạn <nến>.",
            CoverPath = "~/images/lumi/relax/evening-reading.webp",
            ReadMinutes = 1,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.RelaxArticles.Add(article);
        await db.SaveChangesAsync();

        var url = $"/Home/Relax/{article.Slug}";
        Assert.DoesNotContain(url, await client.GetStringAsync("/Home/Relax"), StringComparison.Ordinal);
        using var draft = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, draft.StatusCode);

        article.PublishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Contains(url, await client.GetStringAsync("/Home/Relax"), StringComparison.Ordinal);
        using var published = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.True(published.Headers.CacheControl?.NoStore);
        var html = await published.Content.ReadAsStringAsync();
        Assert.Contains("&lt;n", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<nến>", html, StringComparison.Ordinal);

        article.PublishedAt = null;
        await db.SaveChangesAsync();
        using var unpublished = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, unpublished.StatusCode);
        Assert.DoesNotContain(url, await client.GetStringAsync("/Home/Relax"), StringComparison.Ordinal);
    }

    private static WebApplicationFactory<global::Program> CreateFactory(string environment, bool requireAuthentication)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(connectionString),
            "Set ConnectionStrings__DefaultConnection to an isolated SQL Server test database.");

        return new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Admin:RequireAuthentication"] = requireAuthentication.ToString(),
                ["Database:UseCustomerCatalog"] = "true",
                ["Database:UseAdminOrders"] = "true",
                ["Logging:EventLog:LogLevel:Default"] = "None"
            }));
            builder.ConfigureTestServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
        });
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
