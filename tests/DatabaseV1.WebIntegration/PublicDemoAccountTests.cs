using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Models;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class AdminAuthorizationTests
{
    [Fact]
    public async Task Public_demo_accounts_use_sample_admin_data_and_cannot_write_production_data()
    {
        const string adminDemoPassword = "PublicAdmin-test123";
        const string customerDemoPassword = "PublicCustomer-test123";
        using var factory = CreateFactory("Production", requireAuthentication: true);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var provisioner = scope.ServiceProvider.GetRequiredService<PublicDemoAccountProvisioner>();
            await provisioner.ProvisionAsync(adminDemoPassword, customerDemoPassword);
            await provisioner.ProvisionAsync(adminDemoPassword, customerDemoPassword);
        }

        using var administrator = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var customer = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var unauthenticated = await anonymous.GetAsync("/Admin/Demo");
        Assert.Equal(HttpStatusCode.Redirect, unauthenticated.StatusCode);

        var adminToken = ReadAntiforgeryToken(await administrator.GetStringAsync("/Admin/Login"));
        using var adminLogin = await PostWithToken(administrator, "/Admin/Login", adminToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = PublicDemoAccess.AdministratorEmail,
                ["Password"] = adminDemoPassword,
                ["ReturnUrl"] = "/Admin/Customers"
            }));
        Assert.Equal(HttpStatusCode.Redirect, adminLogin.StatusCode);
        Assert.Equal("/Admin/Demo", adminLogin.Headers.Location?.OriginalString);
        var samplePage = WebUtility.HtmlDecode(await administrator.GetStringAsync("/Admin/Demo?days=7"));
        Assert.Contains("Thống kê bán hàng mẫu", samplePage);
        Assert.Contains("DEMO-006", samplePage);
        Assert.DoesNotContain("DEMO-001", samplePage);
        Assert.Contains("DEMO-001", await administrator.GetStringAsync("/Admin/Demo?days=90"));
        foreach (var privatePath in new[] { "/Admin/Analytics", "/Admin/Orders", "/Admin/Customers/Data", "/Admin/Support" })
        {
            using var access = await administrator.GetAsync(privatePath);
            Assert.Equal(HttpStatusCode.Forbidden, access.StatusCode);
        }
        using var adminWrite = await PostWithToken(administrator, "/Admin/Products/Data",
            ReadAntiforgeryToken(samplePage), JsonContent.Create(new { name = "Blocked public demo write" }));
        Assert.Equal(HttpStatusCode.Forbidden, adminWrite.StatusCode);

        var customerToken = ReadAntiforgeryToken(await customer.GetStringAsync("/Home/SignIn"));
        using var customerLogin = await PostWithToken(customer, "/Home/SignIn", customerToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = PublicDemoAccess.CustomerEmail,
                ["Password"] = customerDemoPassword,
                ["ReturnUrl"] = "/Home/Account"
            }));
        Assert.Equal(HttpStatusCode.Redirect, customerLogin.StatusCode);
        var accountPage = WebUtility.HtmlDecode(await customer.GetStringAsync("/Home/Account"));
        Assert.Contains("Tài khoản khách dùng thử", accountPage);
        using var deniedDemoAdmin = await customer.GetAsync("/Admin/Demo");
        Assert.Equal(HttpStatusCode.Forbidden, deniedDemoAdmin.StatusCode);
        var checkout = await customer.GetStringAsync("/Home/Checkout");
        var checkoutToken = ReadAntiforgeryToken(checkout);
        using var purchase = await PostWithToken(customer, "/Home/Checkout", checkoutToken, JsonContent.Create(new { }));
        Assert.Equal(HttpStatusCode.Forbidden, purchase.StatusCode);
        using var suggestions = await PostWithToken(customer, "/Home/Recommendations/Cart", checkoutToken,
            JsonContent.Create(new { variantIds = Array.Empty<int>() }));
        Assert.Equal(HttpStatusCode.OK, suggestions.StatusCode);
        using var logout = await PostWithToken(customer, "/Home/SignOut", ReadAntiforgeryToken(accountPage));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        using var accountAfterLogout = await customer.GetAsync("/Home/Account");
        Assert.Equal(HttpStatusCode.Redirect, accountAfterLogout.StatusCode);
    }
}
