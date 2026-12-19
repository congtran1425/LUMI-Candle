using System.Security.Claims;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LUMI_Candle.Controllers;

[Authorize(Policy = CustomerAccountDefaults.Policy)]
[AutoValidateAntiforgeryToken]
public sealed class ProductReviewsController(
    ICustomerCatalogService catalog, ProductReviewService reviews, RecommendationService recommendations,
    IConfiguration configuration) : Controller
{
    private const int ReviewRequestSize = 16 * 1024 * 1024;
    private string? CustomerId => User.FindFirstValue(ClaimTypes.NameIdentifier);
    private bool UsesDatabase => configuration.GetValue("Database:UseCustomerCatalog", true);

    [HttpPost("/Home/ProductDetail/{id:int}/Reviews")]
    [RequestSizeLimit(ReviewRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = ReviewRequestSize, ValueLengthLimit = 4_096)]
    [EnableRateLimiting("review-submit")]
    public async Task<IActionResult> Create(int id, [FromForm] ProductReviewInput input, CancellationToken cancellationToken)
    {
        if (!UsesDatabase || await catalog.GetActiveProductAsync(id, cancellationToken) is not { } product)
            return NotFound();

        if (CustomerId is not { } customerId)
            return Forbid();

        if (!ModelState.IsValid)
            return await ShowErrorAsync(product, customerId, input, "Vui lòng kiểm tra lại thông tin đánh giá.", cancellationToken);

        try
        {
            await reviews.CreateAsync(id, input.OrderItemId, customerId, input.Rating, input.Comment, input.Images, cancellationToken);
            TempData["ReviewFeedback"] = "Cảm ơn bạn đã đánh giá!";
            return BackToProduct(id, ProductReviewFilter.Default);
        }
        catch (ProductReviewException exception)
        {
            return await ShowErrorAsync(product, customerId, input, exception.Message, cancellationToken);
        }
    }

    [HttpPost("/Home/Reviews/{reviewId:int}/Helpful")]
    public async Task<IActionResult> Helpful(int reviewId, [FromForm] int productId, CancellationToken cancellationToken)
    {
        if (!UsesDatabase)
            return NotFound();

        if (CustomerId is not { } customerId)
            return Forbid();

        var filter = ProductReviewFilter.Read(Request.Query);
        try
        {
            productId = await reviews.ToggleHelpfulAsync(reviewId, customerId, cancellationToken);
        }
        catch (ProductReviewException exception)
        {
            if (productId <= 0)
                return BadRequest();

            TempData["ReviewError"] = exception.Message;
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }

        return BackToProduct(productId, filter);
    }

    private RedirectToActionResult BackToProduct(int productId, ProductReviewFilter filter) =>
        RedirectToAction("ProductDetail", "Home", filter.RouteValues(productId), "danh-gia");

    private async Task<IActionResult> ShowErrorAsync(CustomerProduct product, string customerId,
        ProductReviewInput input, string error, CancellationToken cancellationToken)
    {
        var filter = ProductReviewFilter.Read(Request.Query);
        var page = await reviews.GetPublicAsync(product.Id, customerId, filter.Rating, filter.WithImages, filter.Sort, filter.Page, cancellationToken);
        Response.StatusCode = StatusCodes.Status400BadRequest;
        var suggested = await recommendations.GetProductRecommendationsAsync(product.Id, cancellationToken);
        return View("~/Views/Home/ProductDetail.cshtml", new ProductDetailPageModel(product, page, filter, input, error)
        {
            Recommendations = suggested
        });
    }
}
