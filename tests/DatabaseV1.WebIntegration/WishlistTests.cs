using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services.Customers;
using LUMI_Candle.Services.Promotions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Storefront_pages_resolve_shared_cart_and_wishlist_modules_to_versioned_urls()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        await SignInWishlistTestCustomerAsync(users, client, "Kiểm thử tài nguyên");

        foreach (var path in new[] { "/", "/Home/Products", "/Home/Search?q=nen", "/Home/Wishlist", "/Home/Orders", "/Home/Cart", "/Home/Checkout" })
        {
            var html = await client.GetStringAsync(path);
            var map = Assert.Single(Regex.Matches(html, "<script type=\"importmap\">(.*?)</script>", RegexOptions.Singleline));
            using var parsed = JsonDocument.Parse(map.Groups[1].Value);
            var imports = parsed.RootElement.GetProperty("imports");
            foreach (var module in new[] { "/js/customer/storage.js", "/js/store-api.js" })
                Assert.StartsWith(module + "?v=", imports.GetProperty(module).GetString());
        }
    }

    [Fact]
    public async Task Wishlist_is_private_merges_guest_skus_and_retains_products_taken_off_sale()
    {
        using var factory = CreateDatabaseFactory();
        using var buyerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var service = scope.ServiceProvider.GetRequiredService<WishlistService>();

        using var guest = await buyerClient.GetAsync("/Home/Wishlist");
        Assert.Equal(HttpStatusCode.Redirect, guest.StatusCode);

        var buyer = await SignInWishlistTestCustomerAsync(users, buyerClient, "Khách yêu thích");
        var other = await SignInWishlistTestCustomerAsync(users, otherClient, "Khách khác");
        var first = NewWishlistTestProduct("Nến được lưu");
        var second = NewWishlistTestProduct("Nến ưu đãi");
        var cheaperSoldOut = new ProductVariant { Name = "Hũ nhỏ", Price = 80_000m, Stock = 0, IsActive = true };
        second.Variants.Add(cheaperSoldOut);
        var stopped = NewWishlistTestProduct("Nến đã dừng");
        stopped.IsActive = false;
        db.Products.AddRange(first, second, stopped);
        await db.SaveChangesAsync();

        var token = ReadAntiforgeryToken(await buyerClient.GetStringAsync("/Home/Wishlist"));
        var toggleUrl = $"/Home/Wishlist/Toggle/{first.ProductId}";
        using var missingAntiforgery = await buyerClient.PostAsync(toggleUrl, null);
        Assert.Equal(HttpStatusCode.BadRequest, missingAntiforgery.StatusCode);

        using (var save = await PostWithToken(buyerClient, toggleUrl, token))
        {
            save.EnsureSuccessStatusCode();
            Assert.Equal(new WishlistToggleResult(true, 1), await save.Content.ReadFromJsonAsync<WishlistToggleResult>());
        }
        using (var remove = await PostWithToken(buyerClient, toggleUrl, token))
        {
            remove.EnsureSuccessStatusCode();
            Assert.Equal(new WishlistToggleResult(false, 0), await remove.Content.ReadFromJsonAsync<WishlistToggleResult>());
        }

        // Retrying the same desired state from two requests is idempotent.
        var saves = await Task.WhenAll(
            PostWithToken(buyerClient, toggleUrl, token, JsonContent.Create(new { saved = true })),
            PostWithToken(buyerClient, toggleUrl, token, JsonContent.Create(new { saved = true })));
        foreach (var save in saves)
        {
            using (save)
            {
                save.EnsureSuccessStatusCode();
                Assert.True((await save.Content.ReadFromJsonAsync<WishlistToggleResult>())!.Saved);
            }
        }
        Assert.Equal(1, await db.WishlistItems.CountAsync(item => item.CustomerUserId == buyer.Id && item.ProductId == first.ProductId));
        Assert.Empty((await otherClient.GetFromJsonAsync<int[]>("/Home/Wishlist/Ids"))!);

        using var stoppedSave = await PostWithToken(buyerClient, $"/Home/Wishlist/Toggle/{stopped.ProductId}", token,
            JsonContent.Create(new { saved = true }));
        Assert.Equal(HttpStatusCode.Conflict, stoppedSave.StatusCode);

        using var merge = await PostWithToken(buyerClient, "/Home/Wishlist/Merge", token,
            JsonContent.Create(new { skus = new[] { first.SKU, second.SKU, second.SKU, stopped.SKU, "MISSING-WISH-SKU" } }));
        merge.EnsureSuccessStatusCode();
        var merged = (await merge.Content.ReadFromJsonAsync<WishlistMergeResult>())!;
        Assert.Equal(1, merged.Added);
        Assert.Equal(new[] { first.SKU, second.SKU }, merged.SavedSkus);
        Assert.Contains(stopped.SKU, merged.IgnoredSkus);
        Assert.Contains("MISSING-WISH-SKU", merged.IgnoredSkus);
        Assert.Equal(new[] { first.ProductId, second.ProductId },
            (await buyerClient.GetFromJsonAsync<int[]>("/Home/Wishlist/Ids"))!.Order().ToArray());

        var expectedVariant = second.Variants.Single(variant => variant.Stock > 0);
        var promotions = scope.ServiceProvider.GetRequiredService<AdminPromotionService>();
        var promotionId = await promotions.SaveAsync(null, new PromotionInput("Ưu đãi wishlist QA", PromotionKinds.Normal,
            PromotionScopes.Selected, null, null, null, DateTimeOffset.UtcNow.AddMinutes(-1), null, true, null,
            [new PromotionItemInput(expectedVariant.VariantId, 90_000m, null, null)]), default);
        try
        {
            var line = await buyerClient.GetFromJsonAsync<CustomerCartLine>($"/Home/Wishlist/CartLine/{second.ProductId}");
            Assert.NotNull(line);
            Assert.Equal(expectedVariant.VariantId, line.VariantId);
            Assert.Equal("90000", line.Price);
            Assert.Equal(1, line.Quantity);
            var page = await service.GetPageAsync(buyer.Id, default);
            Assert.Equal(second.ProductId, page[0].Id);
            Assert.Equal(90_000m, page[0].Price);
            Assert.Equal(expectedVariant.VariantId, page[0].CartLine!.VariantId);
        }
        finally
        {
            await db.Promotions.Where(row => row.PromotionId == promotionId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsActive, false));
        }

        first.IsActive = false;
        await db.SaveChangesAsync();
        var afterStop = WebUtility.HtmlDecode(await buyerClient.GetStringAsync("/Home/Wishlist"));
        Assert.Contains(first.Name, afterStop);
        Assert.Contains("Ngừng bán", afterStop);
        Assert.Contains(first.ProductId, (await buyerClient.GetFromJsonAsync<int[]>("/Home/Wishlist/Ids"))!);
        using var cannotAdd = await buyerClient.GetAsync($"/Home/Wishlist/CartLine/{first.ProductId}");
        Assert.Equal(HttpStatusCode.Conflict, cannotAdd.StatusCode);
        using var notOwned = await otherClient.GetAsync($"/Home/Wishlist/CartLine/{second.ProductId}");
        Assert.Equal(HttpStatusCode.NotFound, notOwned.StatusCode);
        Assert.Empty(await service.GetProductIdsAsync(other.Id, default));

        buyer.LockedAt = DateTime.UtcNow;
        buyer.LockoutEnabled = true;
        buyer.LockoutEnd = DateTimeOffset.MaxValue;
        Assert.True((await users.UpdateSecurityStampAsync(buyer)).Succeeded);
        using var locked = await PostWithToken(buyerClient, toggleUrl, token, JsonContent.Create(new { saved = false }));
        Assert.True(locked.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);
        Assert.Contains(first.ProductId, await service.GetProductIdsAsync(buyer.Id, default));
    }

    [Fact]
    public async Task Wishlist_limit_is_enforced_across_concurrent_requests_and_merge_preserves_deferred_skus()
    {
        using var factory = CreateDatabaseFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<CustomerUser>>();
        var service = scope.ServiceProvider.GetRequiredService<WishlistService>();
        var email = $"wish-limit-{Guid.NewGuid():N}@example.test";
        var user = new CustomerUser { UserName = email, Email = email, DisplayName = "Khách giới hạn QA" };
        Assert.True((await users.CreateAsync(user)).Succeeded);
        var products = Enumerable.Range(1, 101).Select(index => NewWishlistTestProduct($"Nến giới hạn {index}")).ToArray();
        db.Products.AddRange(products);
        await db.SaveChangesAsync();

        try
        {
            Assert.Equal(99, (await service.MergeAsync(user.Id, products.Take(99).Select(product => product.SKU).ToArray(), default)).Added);

            async Task<bool> SaveAsync(int id)
            {
                await using var otherScope = factory.Services.CreateAsyncScope();
                try
                {
                    await otherScope.ServiceProvider.GetRequiredService<WishlistService>().ToggleAsync(user.Id, id, default, saved: true);
                    return true;
                }
                catch (WishlistException exception)
                {
                    Assert.Contains("100", exception.Message);
                    return false;
                }
            }

            var results = await Task.WhenAll(SaveAsync(products[99].ProductId), SaveAsync(products[100].ProductId));
            Assert.Single(results, result => result);
            var ids = await service.GetProductIdsAsync(user.Id, default);
            Assert.Equal(100, ids.Count);
            var deferred = products.Single(product => !ids.Contains(product.ProductId));
            var merged = await service.MergeAsync(user.Id, [products[0].SKU, deferred.SKU], default);
            Assert.Equal(0, merged.Added);
            Assert.Equal(new[] { products[0].SKU }, merged.SavedSkus);
            Assert.Empty(merged.IgnoredSkus);
            await Assert.ThrowsAsync<ArgumentException>(() => service.MergeAsync(user.Id,
                products.Select(product => product.SKU).ToArray(), default));
        }
        finally
        {
            var productIds = products.Select(product => product.ProductId).ToArray();
            await db.WishlistItems.Where(item => item.CustomerUserId == user.Id).ExecuteDeleteAsync();
            await db.ProductVariants.Where(variant => productIds.Contains(variant.ProductId)).ExecuteDeleteAsync();
            await db.Products.Where(product => productIds.Contains(product.ProductId)).ExecuteDeleteAsync();
        }
    }

    private static Product NewWishlistTestProduct(string name, int stock = 12) => new()
    {
        SKU = $"WISH-{Guid.NewGuid():N}".ToUpperInvariant(),
        Name = name, CategoryId = 1, ScentGroupId = 1, IsActive = true,
        ImagePath = "/images/products/defaults/CANDLE-LAV-001.png",
        Variants = [new ProductVariant
        {
            Name = "Hũ tiêu chuẩn", Price = 180_000m, Stock = stock, IsActive = true,
            IsCover = true, ImagePath = "/images/products/defaults/CANDLE-LAV-001.png"
        }]
    };

    private static async Task<CustomerUser> SignInWishlistTestCustomerAsync(UserManager<CustomerUser> users,
        HttpClient client, string displayName)
    {
        const string password = "WishlistTest123";
        var email = $"wish-{Guid.NewGuid():N}@example.test";
        var user = new CustomerUser { UserName = email, Email = email, DisplayName = displayName };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, CustomerAccountDefaults.Role)).Succeeded);
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/SignIn"));
        using var signedIn = await PostWithToken(client, "/Home/SignIn", token,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email, ["Password"] = password
            }));
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        return user;
    }
}
