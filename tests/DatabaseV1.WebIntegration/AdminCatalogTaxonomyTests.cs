using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Catalog;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class AdminAuthorizationTests
{
    [Fact]
    public async Task Catalog_taxonomy_admin_protects_requests_and_manages_both_lists()
    {
        using var factory = CreateFactory("Production", requireAuthentication: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var unique = Guid.NewGuid().ToString("N");
        var adminEmail = $"taxonomy-admin-{unique}@example.test";
        var customerEmail = $"taxonomy-customer-{unique}@example.test";
        const string adminPassword = "CatalogAdmin123";
        const string customerPassword = "CatalogCustomer123";
        await services.GetRequiredService<AdminAccountProvisioner>().ProvisionAsync(adminEmail, adminPassword);
        var users = services.GetRequiredService<UserManager<CustomerUser>>();
        var customer = new CustomerUser { Email = customerEmail, UserName = customerEmail, DisplayName = "Khách kiểm thử" };
        Assert.True((await users.CreateAsync(customer, customerPassword)).Succeeded);
        Assert.True((await users.AddToRoleAsync(customer, CustomerAccountDefaults.Role)).Succeeded);

        var options = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true };
        using var anonymous = factory.CreateClient(options);
        using var buyer = factory.CreateClient(options);
        using var admin = factory.CreateClient(options);
        const string route = "/Admin/Catalog";
        var categories = route + "/categories";
        var scents = route + "/scent-groups";

        using var buyerLogin = await SignInForProductReviewsAsync(buyer, "/Home/SignIn", customerEmail, customerPassword);
        Assert.Equal(HttpStatusCode.Redirect, buyerLogin.StatusCode);
        using var adminLogin = await SignInForProductReviewsAsync(admin, "/Admin/Login", adminEmail, adminPassword);
        Assert.Equal(HttpStatusCode.Redirect, adminLogin.StatusCode);

        using var deniedAnonymous = await anonymous.GetAsync(categories);
        Assert.Equal(HttpStatusCode.Redirect, deniedAnonymous.StatusCode);
        using var deniedBuyer = await buyer.GetAsync(scents);
        Assert.Equal(HttpStatusCode.Forbidden, deniedBuyer.StatusCode);
        using var missingToken = await admin.PostAsJsonAsync(categories, new { name = "Không có token", isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);

        var markup = WebUtility.HtmlDecode(await admin.GetStringAsync(route + "?tab=scent-groups"));
        Assert.Contains("Tên nhóm hương", markup);
        Assert.Contains("Màu nhãn trên website", markup);
        var token = ReadAntiforgeryToken(markup);

        var name = $"Danh mục {unique}";
        using var created = await Save(categories, new { name = $"  {name}  ", description = "Nến thơm", isActive = true });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var list = (await admin.GetFromJsonAsync<CatalogTaxonomyRow[]>(categories))!;
        var added = Assert.Single(list, item => item.Name == name);
        Assert.Equal(0, added.ProductCount);
        var productOptions = WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Products"));
        Assert.Contains($"value=\"{added.Id}\">{name}</option>", productOptions);

        using var duplicate = await Save(categories, new { name = name.ToUpperInvariant(), isActive = true });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var reorderMissing = await Save(categories + "/Reorder", new { ids = new[] { added.Id } });
        Assert.Equal(HttpStatusCode.BadRequest, reorderMissing.StatusCode);
        using var reorder = await Save(categories + "/Reorder", new
        {
            ids = new[] { added.Id }.Concat(list.Where(item => item.Id != added.Id).Select(item => item.Id))
        });
        Assert.Equal(HttpStatusCode.OK, reorder.StatusCode);
        Assert.Equal(added.Id, (await admin.GetFromJsonAsync<CatalogTaxonomyRow[]>(categories))![0].Id);

        var scentName = $"Nhóm {unique}";
        using var invalid = await Save(scents, new { name = scentName, colorHex = "#GG1111", isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var scentCreated = await Save(scents,
            new { name = scentName, notes = "Cam, chanh", colorHex = "#A98B74", isActive = true });
        Assert.Equal(HttpStatusCode.OK, scentCreated.StatusCode);
        var scent = Assert.Single((await admin.GetFromJsonAsync<CatalogTaxonomyRow[]>(scents))!, item => item.Name == scentName);
        Assert.Equal("#a98b74", scent.ColorHex);
        Assert.Equal("Cam, chanh", scent.Notes);
        using var edit = await Save($"{scents}/{scent.Id}",
            new { name = scentName, notes = "Cam", colorHex = "#e8b9bd", isActive = true });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        var db = services.GetRequiredService<ApplicationDbContext>();
        var product = new Product
        {
            CategoryId = added.Id, ScentGroupId = scent.Id, SKU = "TAX-" + unique, Name = "Nến " + unique,
            IsActive = true, Variants =
            [
                new ProductVariant { Name = "150g", Price = 90000, Stock = 4, IsActive = true, IsCover = true,
                    ImagePath = "/images/products/defaults/CANDLE-LAV-001.png" }
            ]
        };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var detail = $"/Home/ProductDetail/{product.ProductId}";

        using var referenced = await PostWithToken(admin, $"{categories}/{added.Id}/Delete", token);
        Assert.Equal(HttpStatusCode.Conflict, referenced.StatusCode);
        Assert.Contains("còn 1 sản phẩm", WebUtility.HtmlDecode(await ReadMessage(referenced)));
        using var hideScent = await PostWithToken(admin, $"{scents}/{scent.Id}/Toggle", token);
        Assert.Equal(HttpStatusCode.OK, hideScent.StatusCode);
        Assert.Contains(product.Name, WebUtility.HtmlDecode(await buyer.GetStringAsync(detail)));

        var checkoutToken = ReadAntiforgeryToken(await buyer.GetStringAsync("/Home/Checkout"));
        using var firstOrder = await CreateCheckout();
        Assert.Equal(HttpStatusCode.OK, firstOrder.StatusCode);
        var order = (await firstOrder.Content.ReadFromJsonAsync<OrderReply>())!;

        using var hidden = await PostWithToken(admin, $"{categories}/{added.Id}/Toggle", token);
        Assert.Equal(HttpStatusCode.OK, hidden.StatusCode);
        using var publicDetail = await buyer.GetAsync(detail);
        Assert.Equal(HttpStatusCode.NotFound, publicDetail.StatusCode);
        Assert.DoesNotContain(product.Name, WebUtility.HtmlDecode(await buyer.GetStringAsync("/Home/Products?page=50")));
        Assert.DoesNotContain(detail, await buyer.GetStringAsync("/Home/Search?q=" + unique));
        Assert.DoesNotContain(product.SKU, await buyer.GetStringAsync("/Home/CheckoutCatalog"));
        using var rejectedOrder = await CreateCheckout();
        Assert.Equal(HttpStatusCode.Conflict, rejectedOrder.StatusCode);
        Assert.Equal(3, await db.ProductVariants.Where(item => item.ProductId == product.ProductId)
            .Select(item => item.Stock).SingleAsync());
        Assert.Contains(order.OrderCode, WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Orders/" + order.OrderId)));

        var adminDetail = WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Products/" + product.ProductId));
        Assert.Contains(name + " (đã ẩn)", adminDetail);
        Assert.Contains(scentName + " (đã ẩn)", adminDetail);
        var customerCatalog = services.GetRequiredService<ICustomerCatalogService>();
        Assert.Null(await customerCatalog.GetActiveProductAsync(product.ProductId));
        var catalog = services.GetRequiredService<ICatalogService>();
        var updated = await catalog.UpdateAdminProductAsync(product.ProductId, new SaveAdminProductRequest
        {
            Sku = product.SKU, Name = product.Name, CategoryId = added.Id, ScentGroupId = scent.Id,
            IsActive = true, UpdatedAt = product.UpdatedAt
        });
        Assert.Equal(added.Id, updated.CategoryId);
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.CreateAdminProductAsync(new SaveAdminProductRequest
        {
            Sku = "NEW-" + unique, Name = product.Name, CategoryId = added.Id, ScentGroupId = scent.Id,
            Variants = [new SaveAdminVariantRequest { Name = "150g", Price = 75000, Stock = 1 }]
        }));

        using var show = await PostWithToken(admin, $"{categories}/{added.Id}/Toggle", token);
        Assert.Equal(HttpStatusCode.OK, show.StatusCode);
        Assert.NotNull(await customerCatalog.GetActiveProductAsync(product.ProductId));

        var disposable = $"Xóa được {unique}";
        using var disposableCreated = await Save(categories, new { name = disposable, isActive = false });
        Assert.Equal(HttpStatusCode.OK, disposableCreated.StatusCode);
        var disposableRow = Assert.Single((await admin.GetFromJsonAsync<CatalogTaxonomyRow[]>(categories))!,
            item => item.Name == disposable);
        using var deleted = await PostWithToken(admin, $"{categories}/{disposableRow.Id}/Delete", token);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.DoesNotContain((await admin.GetFromJsonAsync<CatalogTaxonomyRow[]>(categories))!, item => item.Id == disposableRow.Id);

        Task<HttpResponseMessage> Save(string url, object input) =>
            PostWithToken(admin, url, token, JsonContent.Create(input));

        Task<HttpResponseMessage> CreateCheckout() => PostWithToken(buyer, "/Home/Checkout", checkoutToken, JsonContent.Create(new
        {
            CheckoutRequestId = Guid.NewGuid(),
            RecipientName = "Nhận nến",
            Phone = "0901234567",
            ShippingAddress = "Địa chỉ kiểm thử",
            Items = new[] { new CheckoutOrderLine(product.Variants.Single().VariantId, 1, 90000) }
        }));
    }

    private static async Task<string> ReadMessage(HttpResponseMessage response)
    {
        var result = await response.Content.ReadFromJsonAsync<TaxonomyError>();
        return result!.Message;
    }

    private sealed record OrderReply(int OrderId, string OrderCode);
    private sealed record TaxonomyError(string Message);
}
