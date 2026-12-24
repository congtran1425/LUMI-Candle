using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[Route("Admin")]
[Authorize(Policy = AccessPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminController(
    AdminAccessOptions adminAccess,
    IConfiguration configuration,
    IAdminOrderQueryService orderQueries,
    IOrderService orderService,
    ICatalogService catalog,
    ProductReviewService productReviews,
    ProductImageLibrary library,
    AdminDashboardQueryService dashboard,
    ILogger<AdminController> logger,
    CustomerCommunicationStore communications,
    UserManager<CustomerUser> userManager,
    SignInManager<CustomerUser> signInManager) : Controller
{
    public const string AccessPolicy = AdminAccessOptions.Policy;

    [AllowAnonymous]
    [HttpGet("Login")]
    public IActionResult Login(string? returnUrl)
    {
        var localReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        if (!adminAccess.RequireAuthentication && localReturnUrl is null)
            return RedirectToAction(nameof(Analytics));

        return View(new AdminLoginModel { ReturnUrl = localReturnUrl });
    }

    [AllowAnonymous]
    [HttpPost("Login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(AdminLoginModel input)
    {
        if (!ModelState.IsValid)
        {
            ClearPostedPassword();
            return View(input);
        }

        var email = input.Email!.Trim();
        input.Email = email;
        var user = await userManager.FindByEmailAsync(email);
        var isAdmin = user is not null && await userManager.IsInRoleAsync(user, AdminAccessOptions.Role);
        var isDemo = user is not null && await userManager.IsInRoleAsync(user, PublicDemoAccess.AdministratorRole);
        var result = isAdmin || isDemo
            ? await signInManager.PasswordSignInAsync(user!, input.Password!, isPersistent: false, lockoutOnFailure: true)
            : Microsoft.AspNetCore.Identity.SignInResult.Failed;
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, "Email hoặc mật khẩu không đúng.");
            ClearPostedPassword();
            return View(input);
        }

        if (isDemo)
            return RedirectToAction(nameof(PublicDemoController.Analytics), "PublicDemo");

        return Url.IsLocalUrl(input.ReturnUrl) ? LocalRedirect(input.ReturnUrl!) : RedirectToAction(nameof(Analytics));
    }

    [HttpPost("Logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    private void ClearPostedPassword() =>
        ModelState.SetModelValue(nameof(AdminLoginModel.Password), new ValueProviderResult(string.Empty));

    [HttpGet("")]
    [HttpGet("Dashboard")]
    public IActionResult Dashboard(int? days) => RedirectToAction(nameof(Analytics), new { days });

    [HttpGet("Analytics")]
    public async Task<IActionResult> Analytics(int? days, CancellationToken cancellationToken) =>
        View(await dashboard.GetAnalyticsAsync(days, cancellationToken));

    [HttpGet("Dashboard/Data")]
    public async Task<IActionResult> DashboardData(CancellationToken cancellationToken) =>
        Ok(await dashboard.GetAsync(cancellationToken));

    [HttpGet("Support")]
    public async Task<IActionResult> Support(CancellationToken cancellationToken) =>
        View(await communications.GetInboxAsync(cancellationToken));

    [HttpGet("Products")]
    public async Task<IActionResult> Products(CancellationToken cancellationToken)
    {
        var data = await catalog.GetAdminCatalogAsync(cancellationToken);
        var unanswered = await productReviews.GetUnansweredCountsAsync(data.Products.Select(product => product.Id).ToArray(), cancellationToken);
        return View(new AdminProductsPage(data) { UnansweredReviews = unanswered });
    }

    [HttpGet("Products/{id:int}")]
    public async Task<IActionResult> ProductDetail(int id, string? tab, string? q,
        [FromQuery(Name = "phan-hoi")] string? replyFilter,
        [FromQuery(Name = "sao")] int? rating,
        [FromQuery(Name = "sap-xep")] string? sort,
        [FromQuery(Name = "trang")] int page,
        CancellationToken cancellationToken)
    {
        var data = await catalog.GetAdminCatalogAsync(cancellationToken, id);
        if (data.Products.SingleOrDefault() is not { } product)
            return NotFound();

        var model = new AdminProductsPage(data, product);
        if (tab == "danh-gia")
        {
            var filters = AdminProductReviewFilters.Create(q, replyFilter, rating, sort);
            var reviews = await productReviews.GetAdminAsync(id, filters.Query, filters.Reply, filters.Rating,
                filters.Sort, Math.Max(1, page), cancellationToken);
            model = model with { ReviewStats = reviews.Stats, ReviewPage = reviews, ReviewFilters = filters };
        }
        else
        {
            model = model with { ReviewStats = await productReviews.GetStatsAsync(id, cancellationToken) };
        }

        return View("Products", model);
    }

    [HttpPost("Reviews/{reviewId:int}/Reply")]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueLengthLimit = 8_192)]
    public async Task<IActionResult> ReplyToProductReview(int reviewId, [FromForm] string? reply,
        [FromForm] string? returnUrl, [FromForm] int productId, CancellationToken cancellationToken)
    {
        try
        {
            productId = await productReviews.SetReplyAsync(reviewId, reply ?? string.Empty, cancellationToken);
            TempData["ProductReviewMessage"] = "Đã lưu phản hồi";
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ProductReviewException exception)
        {
            TempData["ProductReviewError"] = exception.Message;
            TempData["ProductReviewEditor"] = reviewId;
            TempData["ProductReviewDraft"] = reply ?? string.Empty;
        }

        return ReturnToProductReviews(productId, returnUrl);
    }

    [HttpPost("Reviews/{reviewId:int}/Reply/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveProductReviewReply(int reviewId, [FromForm] string? returnUrl, CancellationToken cancellationToken)
    {
        try
        {
            var productId = await productReviews.RemoveReplyAsync(reviewId, cancellationToken);
            TempData["ProductReviewMessage"] = "Đã gỡ phản hồi";
            return ReturnToProductReviews(productId, returnUrl);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost("Reviews/{reviewId:int}/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteProductReview(int reviewId, [FromForm] string? returnUrl, CancellationToken cancellationToken)
    {
        try
        {
            var productId = await productReviews.DeleteAsync(reviewId, cancellationToken);
            TempData["ProductReviewMessage"] = "Đã xóa đánh giá";
            return ReturnToProductReviews(productId, returnUrl);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    private IActionResult ReturnToProductReviews(int productId, string? returnUrl) =>
        Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(ProductDetail), null, new { id = productId, tab = "danh-gia" }, "danh-gia");

    [HttpGet("Products/Data")]
    public async Task<IActionResult> ProductsData(CancellationToken cancellationToken) =>
        Ok(await catalog.GetAdminCatalogAsync(cancellationToken));

    [HttpGet("Products/Images")]
    public Task<IActionResult> ProductImages(CancellationToken cancellationToken) =>
        ProductOperationAsync(() => library.ListAsync(cancellationToken));

    [HttpPost("Products/Images")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ProductImageStore.MaxBytes + 256 * 1024)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> UploadProductImage([FromForm] IFormFile? image, CancellationToken cancellationToken) =>
        ProductOperationAsync(async () =>
        {
            if (Request.Form.Files.Count != 1 || image is null)
                throw new ArgumentException("Vui lòng chọn đúng một ảnh sản phẩm.");
            var path = await library.SaveAsync(image, cancellationToken);
            return new { path };
        });

    [HttpDelete("Products/Images/{key:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteProductImage(Guid key, CancellationToken cancellationToken)
    {
        var result = await ProductOperationAsync(() => library.DeleteAsync(key, cancellationToken));
        return result is OkObjectResult { Value: false }
            ? Conflict(new { message = "Ảnh đang được sử dụng. Hãy thay hoặc gỡ ảnh trên các biến thể trước." })
            : result;
    }

    [HttpPost("Products/Data")]
    [Consumes("application/json")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> CreateProduct([FromBody] SaveAdminProductRequest request, CancellationToken cancellationToken) =>
        ProductOperationAsync(() => catalog.CreateAdminProductAsync(request, cancellationToken));

    [HttpPut("Products/Data/{id:int}")]
    [Consumes("application/json")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateProduct(int id, [FromBody] SaveAdminProductRequest request, CancellationToken cancellationToken) =>
        ProductOperationAsync(() => catalog.UpdateAdminProductAsync(id, request, cancellationToken));

    [HttpPost("Products/Data")]
    [HttpPut("Products/Data/{id:int}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ProductImageStore.MaxBytes + 256 * 1024)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SaveProductWithImage([FromRoute] int? id, [FromForm] SaveAdminProductRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.Form.Files.Count != 1 || request.Image is null || request.RemoveImage)
            ModelState.AddModelError(nameof(request.Image), "Vui lòng chọn đúng một ảnh sản phẩm.");

        return ProductOperationAsync(() => id.HasValue
            ? catalog.UpdateAdminProductAsync(id.Value, request, cancellationToken)
            : catalog.CreateAdminProductAsync(request, cancellationToken));
    }

    [HttpPost("Products/Data/{id:int}/Stop")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> StopProduct(int id, [FromBody] StopAdminProductRequest request, CancellationToken cancellationToken) =>
        ProductOperationAsync(() => catalog.StopSellingAsync(id, request.UpdatedAt, cancellationToken));

    private async Task<IActionResult> ProductOperationAsync<T>(Func<Task<T>> operation)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        try
        {
            return Ok(await operation());
        }
        catch (KeyNotFoundException exception)
        {
            return NotFound(new { message = exception.Message });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Product image storage failed");
            return StatusCode(500, new { message = "Không thể lưu tệp ảnh. Hãy kiểm tra thư mục lưu ảnh rồi thử lại." });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new
            {
                code = "catalog_changed",
                message = "Sản phẩm hoặc biến thể vừa thay đổi. Hãy tải dữ liệu mới trước khi lưu lại."
            });
        }
        catch (DatabaseLockUnavailableException)
        {
            return Conflict(new { message = "Thư viện ảnh đang bận. Vui lòng thử lại." });
        }
        catch (DbUpdateException exception) when (PostgresDatabase.IsUniqueViolation(exception))
        {
            return Conflict(new { message = "Mã SKU hoặc tên biến thể đã được sử dụng." });
        }
    }

    [HttpGet("Orders")]
    public async Task<IActionResult> Orders(string? customerUserId, int? variantId, string? from,
        int? analyticsDays, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(customerUserId) && !User.IsInRole(AdminAccessOptions.Role))
            return Forbid();

        var useDatabase = configuration.GetValue("Database:UseAdminOrders", false);
        ViewData["OrdersCustomerId"] = customerUserId;
        ViewData["UseDatabaseOrders"] = useDatabase;
        ViewData["OrdersFromAnalytics"] = from == "analytics";
        ViewData["OrdersAnalyticsDays"] = analyticsDays is int days && AdminAnalyticsPage.Periods.Contains(days) ? days : 30;
        ViewData["OrdersVariantId"] = variantId;
        if (variantId is int id && useDatabase)
            ViewData["OrdersVariant"] = await orderQueries.GetVariantAsync(id, cancellationToken);
        return View();
    }

    [HttpGet("Orders/Data")]
    public async Task<IActionResult> OrderData(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        return Json(await orderQueries.GetOrdersAsync(cancellationToken));
    }

    [HttpGet("Orders/List")]
    public async Task<IActionResult> OrderList(string? q, string? status, int days = 0, string? sort = null,
        int page = 1, string? customerUserId = null, int? variantId = null, string? from = null,
        CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        if (!string.IsNullOrEmpty(customerUserId) && !User.IsInRole(AdminAccessOptions.Role))
            return Forbid();

        var fromAnalytics = from == "analytics";
        var oldestFirst = sort == "oldest" || (sort == null && fromAnalytics);
        return Json(await orderQueries.GetPageAsync(q, status, days, oldestFirst, page, cancellationToken, customerUserId,
            variantId, fromAnalytics));
    }

    [HttpGet("Orders/{orderId:int}")]
    public async Task<IActionResult> OrderDetail(int orderId, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        var order = await orderQueries.GetOrderAsync(orderId, cancellationToken);
        return order is null ? NotFound() : Json(order);
    }

    [HttpPost("Orders/{orderId:int}/confirm")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmOrder(int orderId, [FromBody] ConfirmOrderRequest request, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);
        try
        {
            await orderService.ConfirmAsync(orderId, request.ShippingFee, request.Note, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOrderTransitionException exception)
        {
            return Conflict(new { message = exception.Message });
        }
        catch (ArgumentOutOfRangeException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpPost("Orders/{orderId:int}/cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelOrder(int orderId, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        try
        {
            await orderService.TransitionAsync(orderId, OrderStatuses.Cancelled, "Đã hủy bởi Admin.", cancellationToken);
            return NoContent();
        }
        catch (CheckoutBusyException)
        {
            Response.Headers.RetryAfter = "1";
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Hệ thống đang xử lý đơn hàng. Vui lòng thử lại." });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOrderTransitionException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    [HttpPost("Orders/{orderId:int}/transition")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TransitionOrder(int orderId, [FromBody] TransitionOrderRequest request, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue("Database:UseAdminOrders", false))
            return NotFound();
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);
        try
        {
            await orderService.TransitionAsync(orderId, request.NewStatus, request.Note, cancellationToken);
            return NoContent();
        }
        catch (CheckoutBusyException)
        {
            Response.Headers.RetryAfter = "1";
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Hệ thống đang xử lý đơn hàng. Vui lòng thử lại." });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOrderTransitionException exception)
        {
            return Conflict(new { message = exception.Message });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    public sealed record ConfirmOrderRequest(decimal ShippingFee, string? Note = null);
    public sealed record TransitionOrderRequest(string NewStatus, string? Note = null);
}
