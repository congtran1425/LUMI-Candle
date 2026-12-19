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
    public async Task Legacy_upload_remains_available_in_library_after_a_variant_changes_its_photo()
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
                    { new StringContent("Bergamot"), "notes.top" },
                    { new StringContent("Lavender"), "notes.heart" },
                    { new StringContent("Amber"), "notes.base" },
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
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(product.ImagePath)).StatusCode);
            Assert.Contains(updated.ImagePath, await client.GetStringAsync("/Home/Products?page=50"));
            using var stale = await PostWithToken(client, editUrl, token, Photo(png, product), HttpMethod.Put);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal(2, directory.GetFiles().Length);
            Assert.True(File.Exists(Path.Combine(directory.FullName, Path.GetFileName(updated.ImagePath))));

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
            Assert.Equal("Bergamot", renamed.Notes.Top);
            Assert.Equal("Lavender", renamed.Notes.Heart);
            Assert.Equal("Amber", renamed.Notes.Base);
            Assert.Contains(updated.ImagePath, await client.GetStringAsync($"/Admin/Products/{updated.Id}"));
            using var removed = await PostWithToken(client, editUrl, token, Edit(renamed, true), HttpMethod.Put);
            Assert.Equal(HttpStatusCode.BadRequest, removed.StatusCode);
            Assert.Contains(updated.ImagePath, await client.GetStringAsync(detailUrl));
            Assert.Equal(3, directory.GetFiles().Length);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Variant_library_requires_real_product_images_and_protects_shared_files()
    {
        var directory = Directory.CreateTempSubdirectory("lumi-variant-test-");
        try
        {
            using var original = CreateDatabaseFactory();
            using var factory = original.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(
                (_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ProductImages:Directory"] = directory.FullName
                })));
            using var client = factory.CreateClient();
            const string library = "/Admin/Products/Images";
            const string products = "/Admin/Products/Data";
            const string bundled = "/images/products/defaults/CANDLE-LAV-001.png";
            var token = ReadAntiforgeryToken(await client.GetStringAsync("/Admin/Products"));
            var root = factory.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
            var png = await File.ReadAllBytesAsync(Path.Combine(root, bundled.TrimStart('/')));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "unrelated.webp"), "keep");
            using var response = await PostWithToken(client, library, token, new MultipartFormDataContent
            {
                { new ByteArrayContent(png), "image", "flower.png" }
            });
            response.EnsureSuccessStatusCode();
            var entries = (await client.GetFromJsonAsync<ProductImageEntry[]>(library))!;
            Assert.Contains(entries, e => e.Path == bundled && e.UploadId is null);
            Assert.DoesNotContain(entries, e => e.Path.Contains("/lumi/") || e.Path.Contains("unrelated"));
            var upload = Assert.Single(entries, e => e.UploadId.HasValue);
            Assert.False(upload.InUse);
            var delete = $"{library}/{upload.UploadId}";
            Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync(delete)).StatusCode);

            var sku = $"GALLERY-{Guid.NewGuid():N}";
            JsonContent Create(string? photo, bool twoCovers = false) => JsonContent.Create(new
            {
                sku, name = "Gallery", categoryId = 1, scentGroupId = 1,
                variants = new[]
                {
                    new { name = "A", price = "80000", stock = 1, imagePath = photo, isCover = twoCovers },
                    new { name = "B", price = "90000", stock = 8, imagePath = (string?)upload.Path, isCover = true }
                }
            });
            foreach (var invalid in new string?[] { null, "/images/lumi/logo.jpg", "/media/products/missing.webp" })
            {
                using var rejected = await PostWithToken(client, products, token, Create(invalid));
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            }
            using var duplicate = await PostWithToken(client, products, token, Create(bundled, true));
            Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
            using var create = await PostWithToken(client, products, token, Create(upload.Path));
            create.EnsureSuccessStatusCode();
            var product = (await create.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
            var editUrl = $"{products}/{product.Id}";
            var detailUrl = $"/Home/ProductDetail/{product.Id}";
            Assert.Equal("B", Assert.Single(product.Variants, v => v.IsCover).Name);
            Assert.All(product.Variants, v => Assert.Equal(upload.Path, v.ImagePath));
            Assert.Contains("90.000", await client.GetStringAsync(detailUrl));
            Assert.True((await client.GetFromJsonAsync<ProductImageEntry[]>(library))!.Single(e => e.UploadId.HasValue).InUse);
            using var stillShared = await PostWithToken(client, delete, token, method: HttpMethod.Delete);
            Assert.Equal(HttpStatusCode.Conflict, stillShared.StatusCode);

            JsonContent Edit(AdminCatalogProduct current, bool remove = false) => JsonContent.Create(new
            {
                sku, current.Name, current.CategoryId, current.ScentGroupId, current.UpdatedAt,
                variants = current.Variants.Select(v => new
                {
                    v.Id, v.Name, v.Price, v.RowVersion, isActive = v.Name == "A", isCover = v.Name == "A",
                    imagePath = v.Name == "A" ? bundled : null, removeImage = v.Name == "B" && remove
                })
            });
            using var swap = await PostWithToken(client, editUrl, token, Edit(product), HttpMethod.Put);
            swap.EnsureSuccessStatusCode();
            var updated = (await swap.Content.ReadFromJsonAsync<AdminCatalogProduct>())!;
            Assert.Equal(bundled, updated.ImagePath);
            Assert.DoesNotContain(upload.Path, await client.GetStringAsync(detailUrl));
            Assert.Contains(upload.Path, await client.GetStringAsync($"/Admin/Products/{product.Id}"));
            using var stillReferenced = await PostWithToken(client, delete, token, method: HttpMethod.Delete);
            Assert.Equal(HttpStatusCode.Conflict, stillReferenced.StatusCode);
            using var stale = await PostWithToken(client, editUrl, token, Edit(product, true), HttpMethod.Put);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            using var detach = await PostWithToken(client, editUrl, token, Edit(updated, true), HttpMethod.Put);
            detach.EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(upload.Path)).StatusCode);
            using var deleted = await PostWithToken(client, delete, token, method: HttpMethod.Delete);
            deleted.EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(upload.Path)).StatusCode);
            Assert.Equal("unrelated.webp", Assert.Single(directory.GetFiles()).Name);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
