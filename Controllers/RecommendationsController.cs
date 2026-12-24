using System.Globalization;
using System.Text.Json;
using LUMI_Candle.Models;
using LUMI_Candle.Services.Catalog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LUMI_Candle.Controllers;

[Route("Home/Recommendations")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class RecommendationsController(RecommendationService recommendations, IConfiguration configuration) : Controller
{
    private bool UsesDatabase => configuration.GetValue("Database:UseCustomerCatalog", true);

    [HttpGet("Product/{productId:int:min(1)}")]
    public async Task<IActionResult> Product(int productId, CancellationToken ct)
    {
        if (!UsesDatabase) return NotFound();
        var result = await recommendations.GetProductRecommendationsAsync(productId, ct);
        var group = result.BoughtTogether;
        return Ok(new
        {
            BoughtTogether = new
            {
                Current = group.Current is { } current ? Map(new RecommendedProduct(current, "current", "Đang xem")) : null,
                Products = group.Products.Select(Map),
                group.BasedOnOrders
            },
            Related = result.Related.Select(Map)
        });
    }

    [HttpPost("Cart")]
    [ValidateAntiForgeryToken]
    [AllowPublicDemoPost]
    [EnableRateLimiting("customer-checkout")]
    [RequestSizeLimit(8192)]
    public async Task<IActionResult> Cart([FromBody] JsonElement input, CancellationToken ct)
    {
        if (!UsesDatabase) return NotFound();
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("variantIds", out var values) ||
            values.ValueKind != JsonValueKind.Array || values.GetArrayLength() > 50)
            return BadRequest();

        var ids = values.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out var id) && id > 0)
            .Select(value => value.GetInt32()).Distinct().ToArray();
        return Ok((await recommendations.GetCartSuggestionsAsync(ids, 4, ct)).Select(Map));
    }

    private object Map(RecommendedProduct item)
    {
        var product = item.Product;
        var starting = item.StartingVariant;
        return new
        {
            ProductId = product.Id,
            product.Sku,
            product.Name,
            product.ScentGroup,
            Image = Url.Content(product.ImagePath),
            FromPrice = Price(starting.Price),
            OriginalPrice = Price(starting.OriginalPrice),
            DiscountPercent = starting.PromotionPrice?.DiscountPercent,
            item.Rating,
            item.ReasonCode,
            item.ReasonText,
            PreferredVariantId = item.DefaultVariant.Id,
            DetailUrl = Url.Action("ProductDetail", "Home", new { id = product.Id }),
            Variants = product.Variants.Select(variant => new
            {
                VariantId = variant.Id,
                variant.Name,
                Price = Price(variant.Price),
                OriginalPrice = Price(variant.OriginalPrice),
                DiscountPercent = variant.PromotionPrice?.DiscountPercent,
                Image = Url.Content(variant.ImagePath ?? product.ImagePath),
                InStock = variant.IsActive && variant.Stock > 0
            })
        };
    }

    private static string Price(decimal value) => value.ToString("0", CultureInfo.InvariantCulture);
}
