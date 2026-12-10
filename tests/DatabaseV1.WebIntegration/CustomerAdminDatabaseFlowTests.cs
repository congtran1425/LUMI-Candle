using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Customer_catalog_checkout_and_admin_order_lifecycle_share_the_database()
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(connectionString), "Set ConnectionStrings__DefaultConnection to the isolated LocalDB E2E database.");

        using var factory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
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
                1, 1, sku, "Web integration candle", "Customer/Admin flow test product", "Top", "Heart", "Base", null,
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

        using var demoFactory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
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
        using var demoClient = demoFactory.CreateClient();
        var demoCatalog = await demoClient.GetAsync("/Home/Products");
        Assert.Equal(HttpStatusCode.OK, demoCatalog.StatusCode);
        Assert.Contains("CANDLE-LAV-001", await demoCatalog.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var demoCheckout = await demoClient.GetAsync("/Home/Checkout");
        Assert.Contains("data-database-checkout=\"false\"", await demoCheckout.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var demoOrders = await demoClient.GetAsync("/Admin/Orders");
        var demoOrdersHtml = await demoOrders.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, demoOrders.StatusCode);
        Assert.Contains("/js/admin/orders.js", demoOrdersHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("/js/admin/orders-database.js", demoOrdersHtml, StringComparison.Ordinal);
    }

    private static string ReadAntiforgeryToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Page did not render an antiforgery token.");
        return match.Groups[1].Value;
    }

    private static Task<HttpResponseMessage> PostWithToken(
        HttpClient client,
        string url,
        string token,
        HttpContent? content = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        request.Headers.Add("RequestVerificationToken", token);
        return client.SendAsync(request);
    }
}
