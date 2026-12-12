using System.Net;
using System.Net.Http.Json;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Admin_manages_one_product_photo_without_losing_it_on_failed_writes()
    {
        var directory = Directory.CreateTempSubdirectory("lumi-image-test-");
        try
        {
            using var original = CreateDatabaseFactory();
            using var factory = original.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(
                (_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ProductImages:Directory"] = directory.FullName
                })));
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var token = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Products"));
            const string url = "/Admin/Products/Data";
            var sku = $"IMG-{Guid.NewGuid():N}";
            var root = factory.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
            var png = await File.ReadAllBytesAsync(Path.Combine(root, "images/products/defaults/CANDLE-LAV-001.png"));
            MultipartFormDataContent Photo(byte[] bytes, AdminCatalogProduct? product = null, string filename = "candle.png")
            {
                var body = new MultipartFormDataContent
                {
                    { new StringContent(sku), "sku" },
                    { new StringContent("Photo test"), "name" },
                    { new StringContent("1"), "categoryId" },
                    { new StringContent("1"), "scentGroupId" },
                    { new ByteArrayContent(bytes), "image", filename }
                };
                if (product is null)
                {
                    body.Add(new StringContent("100g"), "variants[0].name");
                    body.Add(new StringContent("72000"), "variants[0].price");
                    body.Add(new StringContent("5"), "variants[0].stock");
                }
                else if (product.UpdatedAt is DateTime updatedAt)
                    body.Add(new StringContent(updatedAt.ToString("O")), "updatedAt");
                return body;
            }

            using var missingToken = await client.PostAsync(url, Photo(png));
            Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
            using var fake = await PostWithToken(client, url, token, Photo([1, 2, 3]));
            Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);
            var oversized = new byte[ProductImageStore.MaxBytes + 1];
            png.CopyTo(oversized, 0);
            using var tooLarge = await PostWithToken(client, url, token, Photo(oversized));
            Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);
            Assert.Contains("5 MB", await tooLarge.Content.ReadAsStringAsync());
            using var mismatched = await PostWithToken(client, url, token, Photo(png, filename: "photo.jpg"));
            Assert.Equal(HttpStatusCode.BadRequest, mismatched.StatusCode);
            var multiple = Photo(png);
            multiple.Add(new ByteArrayContent(png), "image", "extra.png");
            using var rejected = await PostWithToken(client, url, token, multiple);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Empty(directory.GetFiles());

            using var created = await PostWithToken(client, url, token, Photo(png));
            Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
            var product = (await created.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
            var editUrl = $"{url}/{product.Id}";
            var detailUrl = $"/Home/ProductDetail/{product.Id}";
            Assert.NotNull(product.ImagePath);
            Assert.Matches("^/media/products/[0-9a-f]{32}[.]webp$", product.ImagePath);
            Assert.Equal(5, Assert.Single(product.Variants).Stock);
            var webp = await client.GetByteArrayAsync(product.ImagePath);
            Assert.Equal("WEBP"u8.ToArray(), webp[8..12]);
            Assert.Contains(product.ImagePath, await client.GetStringAsync(detailUrl));
            Assert.Contains(product.ImagePath, await client.GetStringAsync("/Home/CheckoutCatalog"));

            using var duplicate = await PostWithToken(client, url, token, Photo(png));
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Equal(Path.GetFileName(product.ImagePath), Assert.Single(directory.GetFiles()).Name);

            using var replaced = await PostWithToken(client, editUrl, token, Photo(webp, product, "new.webp"), HttpMethod.Put);
            Assert.True(replaced.IsSuccessStatusCode, await replaced.Content.ReadAsStringAsync());
            var updated = (await replaced.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
            Assert.NotNull(updated.ImagePath);
            Assert.NotEqual(product.ImagePath, updated.ImagePath);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(product.ImagePath)).StatusCode);
            Assert.Contains(updated.ImagePath, await client.GetStringAsync("/Home/Products"));
            using var stale = await PostWithToken(client, editUrl, token, Photo(png, product), HttpMethod.Put);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal(Path.GetFileName(updated.ImagePath), Assert.Single(directory.GetFiles()).Name);

            var edit = Photo(png, updated);
            var variant = Assert.Single(updated.Variants);
            edit.Add(new StringContent(variant.Id.ToString()), "variants[0].id");
            edit.Add(new StringContent(variant.Name), "variants[0].name");
            edit.Add(new StringContent("87000"), "variants[0].price");
            edit.Add(new StringContent(Convert.ToBase64String(variant.RowVersion)), "variants[0].rowVersion");
            using var repriced = await PostWithToken(client, editUrl, token, edit, HttpMethod.Put);
            Assert.True(repriced.IsSuccessStatusCode, await repriced.Content.ReadAsStringAsync());
            updated = (await repriced.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
            Assert.Equal("87000", Assert.Single(updated.Variants).Price);
            Assert.Equal(5, Assert.Single(updated.Variants).Stock);
            Assert.NotNull(updated.ImagePath);

            JsonContent Edit(AdminCatalogProduct current, bool removeImage) => JsonContent.Create(new
            {
                sku, name = "Updated photo test", categoryId = 1, scentGroupId = 1, current.UpdatedAt,
                variants = Array.Empty<object>(), removeImage
            });
            using var kept = await PostWithToken(client, editUrl, token, Edit(updated, false), HttpMethod.Put);
            kept.EnsureSuccessStatusCode();
            var renamed = (await kept.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
            Assert.Equal(updated.ImagePath, renamed.ImagePath);
            using var removed = await PostWithToken(client, editUrl, token, Edit(renamed, true), HttpMethod.Put);
            removed.EnsureSuccessStatusCode();
            Assert.Null((await removed.Content.ReadFromJsonAsync<AdminCatalogProduct>())!.ImagePath);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(updated.ImagePath)).StatusCode);
            Assert.DoesNotContain(updated.ImagePath!, await client.GetStringAsync(detailUrl));
            Assert.Empty(directory.GetFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
