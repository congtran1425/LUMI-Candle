using LUMI_Candle.Models;
using LUMI_Candle.Services;
using LUMI_Candle.Services.Blog;
using LUMI_Candle.Services.Catalog;
using LUMI_Candle.Services.Checkout;
using LUMI_Candle.Services.Vouchers;
using LUMI_Candle.Services.Promotions;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Models.Database;
using LUMI_Candle.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Globalization;

namespace LUMI_Candle.Controllers
{
    public class HomeController(
        ICustomerCatalogService customerCatalog,
        IOrderService orderService,
        IPricingService pricing,
        PromotionShowcase showcase,
        BestSellerService bestSellers,
        RecommendationService recommendations,
        DeliveryCatalog deliveryCatalog,
        ZaloPayCheckout zaloPay,
        CheckoutPaymentAccess paymentAccess,
        CustomerCommunicationStore communications,
        IWebHostEnvironment environment,
        IConfiguration configuration,
        UserManager<CustomerUser> userManager,
        SignInManager<CustomerUser> signInManager,
        ApplicationDbContext dbContext,
        BlogArticleService blogArticles,
        BlogCategoryService blogCategories,
        ProductReviewService productReviews,
        TimeProvider clock,
        IPasswordResetEmailSender passwordResetEmailSender,
        ILogger<HomeController> logger) : Controller
    {
        private const string SignUpFailedMessage = "Không thể tạo tài khoản lúc này. Vui lòng thử lại.";
        private const string AccountLockedMessage = "Tài khoản đã bị tạm khóa. Vui lòng liên hệ LUMI để được hỗ trợ.";

        public async Task<IActionResult> Index(CancellationToken cancellationToken)
        {
            var products = await GetCatalogAsync(cancellationToken);
            var featured = products.OrderBy(product =>
            {
                var rank = Array.IndexOf(CustomerCatalog.FeaturedSkus, product.Sku);
                return rank < 0 ? int.MaxValue : rank;
            }).Take(CustomerCatalog.FeaturedSkus.Length).ToArray();
            var campaigns = UseDatabaseCatalog ? await showcase.LoadAsync(products, cancellationToken) : [];
            var best = await LoadHomeBestSellersAsync(products, cancellationToken);
            return View(new HomePageModel(featured) { Campaigns = campaigns, BestSellers = best });
        }

        private async Task<IReadOnlyList<HomeBestSeller>> LoadHomeBestSellersAsync(
            IReadOnlyList<CustomerProduct> products, CancellationToken ct)
        {
            var available = products.Where(product => product.Variants.Any(variant => variant.IsActive && variant.Stock > 0))
                .ToDictionary(product => product.Id);
            if (available.Count == 0) return [];

            IReadOnlyList<BestSellerItem> ranking = [];
            Dictionary<int, DateTime> created = [];
            if (UseDatabaseCatalog)
            {
                try
                {
                    ranking = await bestSellers.GetTopAsync(30, 5, ct);
                    var ids = available.Keys.ToArray();
                    created = await dbContext.Products.AsNoTracking().Where(product => ids.Contains(product.ProductId))
                        .ToDictionaryAsync(product => product.ProductId, product => product.CreatedAt, ct);
                }
                catch (System.Data.Common.DbException exception)
                {
                    logger.LogWarning(exception, "Unable to load homepage sales ranking.");
                }
            }

            var result = ranking.Where(row => available.ContainsKey(row.ProductId))
                .Select(row => new HomeBestSeller(available[row.ProductId], row.SoldQuantity)).ToList();
            var seen = result.Select(row => row.Product.Id).ToHashSet();
            var fallback = available.Values.OrderBy(product =>
            {
                var rank = Array.IndexOf(CustomerCatalog.FeaturedSkus, product.Sku);
                return rank < 0 ? int.MaxValue : rank;
            }).ThenByDescending(product => created.GetValueOrDefault(product.Id)).ThenByDescending(product => product.Id);
            foreach (var product in fallback)
            {
                if (result.Count == 5) break;
                if (seen.Add(product.Id)) result.Add(new HomeBestSeller(product, 0));
            }
            return result;
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [HttpGet]
        public IActionResult Faq() => View();

        [HttpGet]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public IActionResult Contact(string? topic)
        {
            return View(new ContactRequest
            {
                Topic = topic is not null && ContactTopics.Labels.ContainsKey(topic) ? topic : ""
            });
        }

        [HttpPost]
        [Consumes("application/json")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(32768)]
        [EnableRateLimiting("contact-submit")]
        public async Task<IActionResult> Contact([FromBody] ContactRequest request, CancellationToken cancellationToken)
        {
            if (request is null || !ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                await communications.AddMessageAsync(request, cancellationToken);
                return Ok(new { request.RequestId });
            }
            catch (ContactRequestConflictException exception)
            {
                return Conflict(new { message = exception.Message });
            }
            catch (ArgumentException exception)
            {
                return BadRequest(new { message = exception.Message });
            }
        }

        [HttpPost]
        [ActionName(nameof(Contact))]
        [Consumes("application/x-www-form-urlencoded")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(32768)]
        [EnableRateLimiting("contact-submit")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> ContactForm([FromForm] ContactRequest request, CancellationToken cancellationToken)
        {
            if (ModelState.IsValid)
            {
                try
                {
                    await communications.AddMessageAsync(request, cancellationToken);
                    TempData["ContactSent"] = true;
                    return RedirectToAction(nameof(Contact));
                }
                catch (ContactRequestConflictException exception)
                {
                    ModelState.AddModelError(string.Empty, exception.Message + " Vui lòng gửi lại lời nhắn.");
                    Response.StatusCode = StatusCodes.Status409Conflict;
                    return View(nameof(Contact), request);
                }
                catch (ArgumentException exception)
                {
                    ModelState.AddModelError(string.Empty, exception.Message);
                }
            }

            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(nameof(Contact), request);
        }

        [HttpPost]
        [Consumes("application/json")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(8192)]
        [EnableRateLimiting("newsletter-submit")]
        public async Task<IActionResult> SubscribeNewsletter([FromBody] NewsletterRequest request, CancellationToken cancellationToken)
        {
            if (request is null || !ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                await communications.SubscribeAsync(request.Email, cancellationToken);
                return Ok(new { subscribed = true });
            }
            catch (ArgumentException exception)
            {
                return BadRequest(new { message = exception.Message });
            }
        }

        [HttpPost]
        [ActionName(nameof(SubscribeNewsletter))]
        [Consumes("application/x-www-form-urlencoded")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(8192)]
        [EnableRateLimiting("newsletter-submit")]
        public async Task<IActionResult> SubscribeNewsletterForm([FromForm] NewsletterRequest request, CancellationToken cancellationToken)
        {
            var status = "Vui lòng nhập một địa chỉ email hợp lệ.";
            if (ModelState.IsValid)
            {
                try
                {
                    await communications.SubscribeAsync(request.Email, cancellationToken);
                    status = "Cảm ơn bạn đã đăng ký nhận bản tin từ Lumi!";
                }
                catch (ArgumentException exception)
                {
                    status = exception.Message;
                }
            }

            TempData["NewsletterStatus"] = status;
            return RedirectToAction(nameof(Index), "Home", null, "relax");
        }

        [HttpGet]
        public IActionResult About()
        {
            return View();
        }

        [HttpGet("Home/Relax")]
        [HttpGet("goc-thu-gian", Name = "relax-list")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Relax(CancellationToken cancellationToken,
            [FromQuery(Name = "danh-muc")] string? category, [FromQuery(Name = "trang")] int page = 1)
        {
            var articles = await blogArticles.PublicArticles(clock.GetUtcNow())
                .Where(article => article.BlogCategory == null || article.BlogCategory.IsVisible)
                .OrderByDescending(article => article.IsFeatured)
                .ThenByDescending(article => article.PublishedAt)
                .ThenBy(article => article.Id)
                .Select(article => new RelaxArticle(article.Title, article.Slug,
                    article.BlogCategory == null ? article.Category : article.BlogCategory.Name, article.Excerpt,
                    article.CoverPath, article.ReadMinutes, article.IsFeatured,
                    article.BlogCategory == null ? int.MaxValue : article.BlogCategory.SortOrder,
                    article.BlogCategory == null ? "sand" : article.BlogCategory.ColorKey,
                    article.BlogCategory == null ? null : article.BlogCategory.Slug, article.AuthorName))
                .ToListAsync(cancellationToken);

            ViewData["Title"] = "Góc thư giãn";
            ViewData["IsRelaxPage"] = true;
            var counts = await blogCategories.PublicCountsAsync(cancellationToken);
            return View(RelaxPageModel.Create(articles, category, page, counts));
        }

        [HttpGet]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Products([FromServices] ProductQueryService productQueries, CancellationToken cancellationToken)
        {
            var query = ProductQuery.Read(Request.Query);
            var result = await productQueries.QueryAsync(query, cancellationToken, includePrevious: true);
            return View(new ProductListingViewModel(result.Query, result, IsSearch: false));
        }

        [HttpGet("Home/Products/Data")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> ProductsData([FromServices] ProductQueryService productQueries,
            CancellationToken cancellationToken)
        {
            var query = ProductQuery.Read(Request.Query, Request.Query.ContainsKey("q") || Request.Query["search"] == "1");
            if (Request.Query["count"] == "1")
                return Ok(new { total = await productQueries.CountAsync(query, cancellationToken) });
            return Ok(await productQueries.QueryAsync(query, cancellationToken, Request.Query["previous"] == "1"));
        }

        private bool UseDatabaseCatalog => configuration.GetValue("Database:UseCustomerCatalog", true);

        private Task<IReadOnlyList<CustomerProduct>> GetCatalogAsync(CancellationToken cancellationToken) =>
            UseDatabaseCatalog ? customerCatalog.GetActiveProductsAsync(cancellationToken) : Task.FromResult(CustomerCatalog.Products);

        [HttpGet]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Search([FromServices] ProductQueryService productQueries, CancellationToken cancellationToken)
        {
            var query = ProductQuery.Read(Request.Query, search: true);
            if (string.IsNullOrWhiteSpace(query.Keyword))
                return View(new ProductListingViewModel(query, null, IsSearch: true));
            var result = await productQueries.QueryAsync(query, cancellationToken, includePrevious: true);
            return View(new ProductListingViewModel(result.Query, result, IsSearch: true));
        }

        [HttpGet]
        public async Task<IActionResult> ProductDetail(int? id, CancellationToken cancellationToken)
        {
            var productId = id ?? 1;
            var product = UseDatabaseCatalog
                ? await customerCatalog.GetActiveProductAsync(productId, cancellationToken)
                : CustomerCatalog.Products.FirstOrDefault(item => item.Id == productId);
            if (!ModelState.IsValid || product is null)
                return NotFound();

            var filter = ProductReviewFilter.Read(Request.Query);
            var customerId = User.IsInRole(CustomerAccountDefaults.Role) ? userManager.GetUserId(User) : null;
            var reviews = UseDatabaseCatalog
                ? await productReviews.GetPublicAsync(productId, customerId, filter.Rating, filter.WithImages, filter.Sort, filter.Page, cancellationToken)
                : null;
            var suggested = UseDatabaseCatalog
                ? await recommendations.GetProductRecommendationsAsync(productId, cancellationToken)
                : ProductRecommendations.Empty;
            return View(new ProductDetailPageModel(product, reviews, filter) { Recommendations = suggested });
        }

        [HttpGet]
        public IActionResult Cart()
        {
            ViewData["UseDatabaseCheckout"] = UseDatabaseCheckout;
            ViewData["UseDatabaseCatalog"] = UseDatabaseCatalog;
            return View();
        }

        [HttpGet]
        [Authorize(Policy = CustomerAccountDefaults.Policy)]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> Profile()
        {
            var user = await userManager.GetUserAsync(User);
            if (user is null) return Challenge();
            var profile = await dbContext.CustomerProfiles.FindAsync([user.Id]);
            return View(new CustomerProfileInput
            {
                Name = profile?.FullName ?? user.DisplayName,
                Email = user.Email ?? string.Empty,
                Phone = profile?.Phone,
                Address = profile?.ShippingAddress
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = CustomerAccountDefaults.Policy)]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> Profile(CustomerProfileInput input)
        {
            var user = await userManager.GetUserAsync(User);
            if (user is null) return Challenge();
            input.Name = input.Name?.Trim() ?? string.Empty;
            input.Phone = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim();
            input.Address = string.IsNullOrWhiteSpace(input.Address) ? null : input.Address.Trim();
            input.Email = user.Email ?? string.Empty;
            if (!ModelState.IsValid) return EditProfileWithErrors(input);

            var profile = await dbContext.CustomerProfiles.FindAsync([user.Id]);
            var phoneChanged = !string.Equals(profile?.Phone, input.Phone, StringComparison.Ordinal);
            var normalizedPhone = phoneChanged ? PhoneNumber.Normalize(input.Phone) : profile?.PhoneNormalized;
            if (phoneChanged && input.Phone is not null && normalizedPhone is null)
            {
                ModelState.AddModelError(nameof(input.Phone), PhoneNumber.InvalidMessage);
                return EditProfileWithErrors(input);
            }

            if (phoneChanged && normalizedPhone is not null && await dbContext.CustomerProfiles.AnyAsync(other =>
                other.UserId != user.Id && other.PhoneNormalized == normalizedPhone, HttpContext.RequestAborted))
            {
                ModelState.AddModelError(nameof(input.Phone), PhoneNumber.DuplicateMessage);
                return EditProfileWithErrors(input);
            }

            if (profile is null)
            {
                profile = new CustomerProfile { UserId = user.Id };
                dbContext.CustomerProfiles.Add(profile);
            }
            profile.FullName = input.Name;
            user.DisplayName = input.Name;
            profile.Phone = input.Phone;
            profile.PhoneNormalized = normalizedPhone;
            profile.ShippingAddress = input.Address;
            profile.UpdatedAt = clock.GetUtcNow().UtcDateTime;
            try
            {
                await dbContext.SaveChangesAsync(HttpContext.RequestAborted);
            }
            catch (DbUpdateException exception) when (IsDuplicatePhone(exception))
            {
                ModelState.AddModelError(nameof(input.Phone), PhoneNumber.DuplicateMessage);
                return EditProfileWithErrors(input);
            }
            TempData["ProfileSaved"] = true;
            return RedirectToAction(nameof(Profile));
        }

        private IActionResult EditProfileWithErrors(CustomerProfileInput input)
        {
            ViewData["ProfileEditing"] = true;
            return View(nameof(Profile), input);
        }

        private static bool IsDuplicatePhone(DbUpdateException exception) =>
            PostgresDatabase.IsUniqueViolation(exception, "IX_CustomerProfiles_PhoneNormalized");

        [HttpGet]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Checkout()
        {
            ViewData["UseDatabaseCheckout"] = UseDatabaseCheckout;
            ViewData["OfferZaloPay"] = UseDatabaseCheckout && zaloPay.IsEnabled && !PublicDemoAccess.IsDemo(User);
            return View();
        }

        [HttpPost]
        [RequestSizeLimit(8_192)]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("customer-checkout")]
        [AllowPublicDemoPost]
        public IActionResult ValidateCheckoutAddress([FromBody] CheckoutAddressInput? input)
        {
            if (input is null || !ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                return Ok(deliveryCatalog.Validate(input));
            }
            catch (ArgumentException exception)
            {
                return BadRequest(new { message = exception.Message });
            }
        }

        [HttpGet]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> CheckoutCatalog(CancellationToken cancellationToken)
        {
            if (!UseDatabaseCheckout)
                return NotFound();

            var products = await customerCatalog.GetActiveProductsAsync(cancellationToken);
            return Ok(products.Select(product => new
            {
                product.Id,
                product.Sku,
                product.Name,
                Image = Url.Content(product.ImagePath),
                Variants = product.Variants.Select(variant => new
                {
                    variant.Id,
                    variant.Name,
                    Image = Url.Content(variant.ImagePath ?? product.ImagePath),
                    Price = variant.Price.ToString("0", CultureInfo.InvariantCulture),
                    variant.Stock,
                    OriginalPrice = variant.OriginalPrice.ToString("0", CultureInfo.InvariantCulture),
                    DiscountPercent = variant.PromotionPrice?.DiscountPercent,
                    PromotionKind = variant.PromotionPrice?.PromotionKind,
                    PerCustomerLimit = variant.PromotionPrice?.PerCustomerLimit,
                    RemainingQuantity = variant.PromotionPrice?.RemainingQuantity,
                    FallbackPrice = variant.PromotionPrice?.FallbackPrice.ToString("0", CultureInfo.InvariantCulture)
                })
            }));
        }

        [HttpGet]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> FeaturedPromotions(CancellationToken cancellationToken)
        {
            var products = UseDatabaseCatalog ? await GetCatalogAsync(cancellationToken) : [];
            var campaigns = UseDatabaseCatalog ? await showcase.LoadAsync(products, cancellationToken) : [];
            return PartialView("_PromotionShowcase", campaigns);
        }

        [HttpPost]
        [RequestSizeLimit(32_768)]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("customer-checkout")]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        [AllowPublicDemoPost]
        public async Task<IActionResult> CheckoutPromotionQuote([FromBody] CustomerPromotionQuoteInput? input,
            CancellationToken cancellationToken)
        {
            if (!UseDatabaseCheckout)
                return NotFound();
            if (input is null || !ModelState.IsValid || input.Items.Any(item => item is null) ||
                input.Items.GroupBy(item => item.VariantId).Any(group => group.Sum(item => (long)item.Quantity) > int.MaxValue))
                return ValidationProblem(ModelState);

            var userId = User.IsInRole(CustomerAccountDefaults.Role) ? userManager.GetUserId(User) : null;
            try
            {
                var quote = await pricing.GetCheckoutQuoteAsync(input.Items.Select(item =>
                    new PromotionQuoteRequestLine(item.VariantId, item.Quantity)), userId,
                    PhoneNumber.Normalize(input.Phone), clock.GetUtcNow().UtcDateTime, cancellationToken);
                return Ok(new
                {
                    Subtotal = quote.Subtotal.ToString("0", CultureInfo.InvariantCulture),
                    Lines = quote.Lines.Select(line => new
                    {
                        line.VariantId, line.Quantity, line.PromotionId, line.PromotionName, line.PromotionKind,
                        UnitPrice = line.UnitPrice.ToString("0", CultureInfo.InvariantCulture),
                        OriginalPrice = line.OriginalPrice.ToString("0", CultureInfo.InvariantCulture)
                    })
                });
            }
            catch (InsufficientStockException)
            {
                return Conflict(new { Message = "Giá hoặc tồn kho đã thay đổi. Vui lòng tải lại giỏ hàng." });
            }
            catch (ArgumentException error)
            {
                return BadRequest(new { error.Message });
            }
        }

        private bool UseDatabaseCheckout => configuration.GetValue("Database:UseCustomerCheckout", false);

        [HttpPost]
        [RequestSizeLimit(65_536)]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("customer-checkout")]
        public async Task<IActionResult> Checkout(
            [FromBody] CustomerCheckoutSubmission submission,
            CancellationToken cancellationToken)
        {
            if (submission is null || !ModelState.IsValid || submission.Items.Any(item => item is null))
                return ValidationProblem(ModelState);

            try
            {
                var address = submission.Delivery is null ? null : deliveryCatalog.Validate(submission.Delivery);
                var delivery = ResolveCheckoutDelivery(submission, address);
                var order = await orderService.CreateOrderAsync(new CheckoutOrderRequest(
                    submission.CheckoutRequestId,
                    address?.RecipientName ?? submission.RecipientName,
                    address?.Phone ?? submission.Phone,
                    address?.ShippingAddress ?? submission.ShippingAddress,
                    submission.Items.Select(item => new CheckoutOrderLine(item.VariantId, item.Quantity, item.ExpectedUnitPrice)).ToArray(),
                    submission.Note,
                    submission.ReplayOnly,
                    User.IsInRole(CustomerAccountDefaults.Role) ? userManager.GetUserId(User) : null,
                    delivery, submission.ExpectedMerchandiseSubtotal, submission.VoucherCode,
                    submission.ExpectedVoucherDiscount), cancellationToken);

                string? paymentUrl = null;
                if (order.PaymentMethod == OrderPaymentMethods.ZaloPay)
                {
                    await zaloPay.StartAsync(order.OrderId, cancellationToken);
                    paymentUrl = Url.Action(nameof(CheckoutPaymentController.Payment), "CheckoutPayment",
                        new { key = paymentAccess.CreateKey(order.CheckoutRequestId) });
                }

                string? successUrl = null;
                if (order.PaymentMethod == OrderPaymentMethods.Cod)
                {
                    var guest = order.CustomerUserId is null;
                    if (guest)
                    {
                        TempData["SignUpOrderCode"] = order.OrderCode;
                        TempData["SignUpName"] = order.RecipientName;
                        TempData["SignUpPhone"] = order.Phone;
                    }
                    successUrl = Url.Action(nameof(OrderReceiptController.Success), "OrderReceipt",
                        new { orderCode = order.OrderCode, key = guest ? paymentAccess.CreateReceiptKey(order.CheckoutRequestId) : null });
                }

                return Ok(new
                {
                    order.OrderId,
                    order.OrderCode,
                    order.Subtotal,
                    subtotalText = order.Subtotal.ToString("0", CultureInfo.InvariantCulture),
                    order.ShippingFee,
                    order.VoucherCode,
                    discountAmount = order.DiscountAmount.ToString("0", CultureInfo.InvariantCulture),
                    order.TotalAmount,
                    totalAmountText = order.TotalAmount?.ToString("0", CultureInfo.InvariantCulture),
                    order.PaymentMethod,
                    order.Status,
                    paymentUrl,
                    successUrl
                });
            }
            catch (CustomerCheckoutLockedException)
            {
                await signInManager.SignOutAsync();
                return StatusCode(StatusCodes.Status403Forbidden, new { code = "customer_locked", message = AccountLockedMessage });
            }
            catch (InsufficientStockException)
            {
                return Conflict(new { code = "insufficient_stock", message = "Giá hoặc tồn kho của một sản phẩm đã thay đổi. Vui lòng kiểm tra lại giỏ hàng." });
            }
            catch (VoucherRejectedException exception)
            {
                return Conflict(new { code = exception.Code, message = exception.Message });
            }
            catch (CheckoutPriceChangedException)
            {
                return Conflict(new { code = "price_changed", message = "Giá bán hoặc phí giao hàng vừa thay đổi. Vui lòng kiểm tra lại trước khi đặt hàng." });
            }
            catch (CheckoutReplayNotFoundException)
            {
                return Conflict(new { code = "checkout_not_found", message = "Lượt đặt cũ chưa tạo đơn. Vui lòng kiểm tra lại giá và tồn kho trước khi đặt." });
            }
            catch (CheckoutBusyException)
            {
                Response.Headers.RetryAfter = "1";
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    code = "checkout_busy",
                    message = "Yêu cầu đặt hàng đang được xử lý. Vui lòng thử lại sau giây lát."
                });
            }
            catch (OrderRequestConflictException)
            {
                return Conflict(new { code = "checkout_request_conflict", message = "Mã yêu cầu đã được dùng cho nội dung khác. Vui lòng tải lại trang và thử lại." });
            }
            catch (ArgumentException exception)
            {
                return BadRequest(new { code = "invalid_checkout", message = exception.Message });
            }
        }

        private CheckoutDelivery? ResolveCheckoutDelivery(CustomerCheckoutSubmission submission, CheckoutAddress? address)
        {
            if (address is null && submission.ShippingMethodCode is null && submission.ExpectedShippingFee is null &&
                submission.PaymentMethod is null)
                return null;

            var shipping = DeliveryCatalog.ShippingOptions.FirstOrDefault(option => option.Code == submission.ShippingMethodCode);
            if (address is null || shipping is null || submission.ExpectedShippingFee is not { } expectedFee)
                throw new ArgumentException("Nhập địa chỉ và chọn phương thức giao hàng trước khi đặt đơn.");

            if (submission.PaymentMethod is not (OrderPaymentMethods.Cod or OrderPaymentMethods.ZaloPay))
                throw new ArgumentException("Chọn phương thức thanh toán hợp lệ.");

            if (submission.PaymentMethod == OrderPaymentMethods.ZaloPay && (!UseDatabaseCheckout || !zaloPay.IsEnabled))
                throw new ArgumentException("ZaloPay hiện chưa sẵn sàng. Bạn có thể chọn COD.");

            return new CheckoutDelivery(address.Email, shipping, submission.PaymentMethod, expectedFee);
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }

        [HttpGet]
        public IActionResult SignIn(string? returnUrl = null) => View(new CustomerSignInInput
        {
            ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null
        });

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SignIn(CustomerSignInInput input)
        {
            if (!ModelState.IsValid)
            {
                ClearPostedPassword(nameof(CustomerSignInInput.Password));
                return View(input);
            }

            var user = await userManager.FindByNameAsync(input.Email.Trim());
            var result = user switch
            {
                null => Microsoft.AspNetCore.Identity.SignInResult.Failed,
                { LockedAt: not null } => Microsoft.AspNetCore.Identity.SignInResult.LockedOut,
                _ => await signInManager.PasswordSignInAsync(user, input.Password, input.RememberMe, lockoutOnFailure: true)
            };

            if (result.Succeeded && user is not null)
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var cancellationToken = HttpContext.RequestAborted;
                var updated = await dbContext.Users
                    .Where(account => account.Id == user.Id && account.LockedAt == null && account.SecurityStamp == user.SecurityStamp)
                    .ExecuteUpdateAsync(update => update.SetProperty(account => account.LastSignInAt, now), cancellationToken);
                if (updated == 0)
                {
                    await signInManager.SignOutAsync();
                    var locked = await dbContext.Users.AnyAsync(
                        account => account.Id == user.Id && account.LockedAt != null, cancellationToken);
                    result = locked ? Microsoft.AspNetCore.Identity.SignInResult.LockedOut : Microsoft.AspNetCore.Identity.SignInResult.Failed;
                }
            }

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.IsLockedOut ? AccountLockedMessage : "Email hoặc mật khẩu không đúng.");
                ClearPostedPassword(nameof(CustomerSignInInput.Password));
                return View(input);
            }

            return LocalRedirect(Url.IsLocalUrl(input.ReturnUrl) ? input.ReturnUrl! : Url.Action(nameof(Index))!);
        }

        [HttpGet]
        public IActionResult RequestPasswordReset() => View(new PasswordResetRequestInput());

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("password-reset-request")]
        public async Task<IActionResult> RequestPasswordReset(PasswordResetRequestInput input, CancellationToken cancellationToken)
        {
            input.Email = input.Email?.Trim() ?? string.Empty;
            if (!ModelState.IsValid)
                return View(input);

            var user = PublicDemoAccess.IsReservedEmail(input.Email) ? null : await userManager.FindByEmailAsync(input.Email);
            if (user is not null && !string.IsNullOrWhiteSpace(user.Email))
            {
                try
                {
                    var token = await userManager.GeneratePasswordResetTokenAsync(user);
                    var pathAndQuery = Url.Action(nameof(ResetPassword), "Home", new { email = user.Email, token });
                    var trustedOrigin = GetPasswordResetOrigin();
                    if (!string.IsNullOrEmpty(pathAndQuery) && trustedOrigin is not null)
                    {
                        var resetUri = new Uri(trustedOrigin, pathAndQuery);
                        await passwordResetEmailSender.SendAsync(user.Email, resetUri.AbsoluteUri, cancellationToken);
                    }
                    else
                    {
                        logger.LogWarning("Password reset email was not sent because the trusted public origin is not configured.");
                    }
                }
                catch (Exception)
                {
                    // Never include the email address, generated link, token, or provider details in logs.
                    logger.LogWarning("Password reset email delivery failed.");
                }
            }

            return View("PasswordResetRequested");
        }

        [HttpGet]
        public async Task<IActionResult> ResetPassword(string? email, string? token)
        {
            var input = new PasswordResetInput { Email = email ?? string.Empty, Token = token ?? string.Empty };
            var user = string.IsNullOrWhiteSpace(email) || PublicDemoAccess.IsReservedEmail(email.Trim())
                ? null : await userManager.FindByEmailAsync(email);
            if (user is null || string.IsNullOrWhiteSpace(token) ||
                !await userManager.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, "ResetPassword", token))
                ViewData["ResetLinkInvalid"] = true;

            return View(input);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(PasswordResetInput input)
        {
            if (!ModelState.IsValid)
            {
                ClearResetPasswords();
                return View(input);
            }

            var email = input.Email.Trim();
            var user = PublicDemoAccess.IsReservedEmail(email) ? null : await userManager.FindByEmailAsync(email);
            if (user is null)
            {
                ViewData["ResetLinkInvalid"] = true;
                ClearResetPasswords();
                return View(input);
            }

            var result = await userManager.ResetPasswordAsync(user, input.Token, input.Password);
            if (!result.Succeeded)
            {
                ViewData["ResetLinkInvalid"] = result.Errors.Any(error =>
                    error.Code is "InvalidToken" or "UserNotFound");
                foreach (var error in result.Errors.Where(error => error.Code is not "InvalidToken" and not "UserNotFound"))
                    ModelState.AddModelError(nameof(input.Password), error.Description);
                ClearResetPasswords();
                return View(input);
            }

            TempData["PasswordResetSucceeded"] = true;
            return RedirectToAction(nameof(SignIn));
        }

        private Uri? GetPasswordResetOrigin()
        {
            var value = configuration["PasswordReset:PublicOrigin"];
            if (!Uri.TryCreate(value, UriKind.Absolute, out var origin) ||
                (origin.Scheme != Uri.UriSchemeHttps && origin.Scheme != Uri.UriSchemeHttp) ||
                !string.IsNullOrEmpty(origin.UserInfo) || origin.Query.Length > 0 || origin.Fragment.Length > 0 || origin.AbsolutePath != "/" ||
                (!environment.IsDevelopment() && origin.Scheme != Uri.UriSchemeHttps))
                return null;

            return origin;
        }

        private void ClearResetPasswords()
        {
            ClearPostedPassword(nameof(PasswordResetInput.Password));
            ClearPostedPassword(nameof(PasswordResetInput.ConfirmPassword));
        }

        [HttpGet]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult SignUp(string? orderCode, string? returnUrl)
        {
            var input = new CustomerSignUpInput { ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null };
            if (!string.IsNullOrEmpty(orderCode) && TempData.Peek("SignUpOrderCode") is string purchase &&
                string.Equals(orderCode, purchase, StringComparison.Ordinal))
            {
                input.Name = TempData["SignUpName"] as string ?? string.Empty;
                input.Phone = TempData["SignUpPhone"] as string ?? string.Empty;
                TempData.Remove("SignUpOrderCode");
            }

            return View(input);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> SignUp(CustomerSignUpInput input)
        {
            var email = input.Email?.Trim() ?? string.Empty;
            var normalizedPhone = PhoneNumber.Normalize(input.Phone);
            if (!string.IsNullOrWhiteSpace(input.Phone) && normalizedPhone is null)
                ModelState.AddModelError(nameof(input.Phone), PhoneNumber.InvalidMessage);
            if (PublicDemoAccess.IsReservedEmail(email))
                ModelState.AddModelError(nameof(input.Email), "Email này được dành cho tài khoản dùng thử.");
            if (!ModelState.IsValid)
            {
                ClearSignUpPasswords();
                return View(input);
            }

            var cancellationToken = HttpContext.RequestAborted;
            if (await dbContext.CustomerProfiles.AnyAsync(profile => profile.PhoneNormalized == normalizedPhone, cancellationToken))
            {
                ModelState.AddModelError(nameof(input.Phone), PhoneNumber.DuplicateMessage);
                ClearSignUpPasswords();
                return View(input);
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var user = new CustomerUser
            {
                UserName = email,
                Email = email,
                DisplayName = input.Name.Trim(),
                CreatedAt = now,
                LastSignInAt = now
            };
            await using (var registration = await dbContext.Database.BeginTransactionAsync(cancellationToken))
            {
                var createResult = await userManager.CreateAsync(user, input.Password);
                if (!createResult.Succeeded)
                {
                    AddSignUpErrors(createResult.Errors);
                    ClearSignUpPasswords();
                    return View(input);
                }

                var addRoleResult = await userManager.AddToRoleAsync(user, CustomerAccountDefaults.Role);
                if (!addRoleResult.Succeeded)
                {
                    ModelState.AddModelError(string.Empty, SignUpFailedMessage);
                    ClearSignUpPasswords();
                    return View(input);
                }

                dbContext.CustomerProfiles.Add(new CustomerProfile
                {
                    UserId = user.Id,
                    FullName = user.DisplayName,
                    Phone = input.Phone.Trim(),
                    PhoneNormalized = normalizedPhone,
                    UpdatedAt = clock.GetUtcNow().UtcDateTime
                });
                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await registration.CommitAsync(cancellationToken);
                }
                catch (DbUpdateException exception) when (IsDuplicatePhone(exception))
                {
                    ModelState.AddModelError(nameof(input.Phone), PhoneNumber.DuplicateMessage);
                    ClearSignUpPasswords();
                    return View(input);
                }
            }

            await signInManager.SignInAsync(user, isPersistent: false);
            return Url.IsLocalUrl(input.ReturnUrl)
                ? LocalRedirect(input.ReturnUrl!) : RedirectToAction("Orders", "CustomerAccount");
        }

        private void AddSignUpErrors(IEnumerable<IdentityError> errors)
        {
            // A field displays one error. Show all missing requirements in that message.
            var codes = errors.Select(error => error.Code).ToHashSet();
            var requirements = new List<string>();
            if (codes.Remove(nameof(IdentityErrorDescriber.PasswordTooShort)))
                requirements.Add($"ít nhất {userManager.Options.Password.RequiredLength} ký tự");
            if (codes.Remove(nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars)))
                requirements.Add($"ít nhất {userManager.Options.Password.RequiredUniqueChars} ký tự khác nhau");
            if (codes.Remove(nameof(IdentityErrorDescriber.PasswordRequiresUpper)))
                requirements.Add("chữ hoa");
            if (codes.Remove(nameof(IdentityErrorDescriber.PasswordRequiresLower)))
                requirements.Add("chữ thường");
            if (codes.Remove(nameof(IdentityErrorDescriber.PasswordRequiresDigit)))
                requirements.Add("chữ số");
            if (codes.Remove(nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric)))
                requirements.Add("ký tự đặc biệt");

            if (requirements.Count > 0)
            {
                var missing = requirements.Count == 1
                    ? requirements[0]
                    : $"{string.Join(", ", requirements.SkipLast(1))} và {requirements[^1]}";
                ModelState.AddModelError(nameof(CustomerSignUpInput.Password), $"Mật khẩu cần có {missing}.");
            }

            const string email = nameof(CustomerSignUpInput.Email);
            var accountErrors = codes.Select(code => code switch
            {
                nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)
                    => (email, "Email này đã được đăng ký."),
                nameof(IdentityErrorDescriber.InvalidEmail) => (email, "Vui lòng nhập địa chỉ email hợp lệ."),
                nameof(IdentityErrorDescriber.InvalidUserName) => (email, "Email chứa ký tự không được hỗ trợ."),
                _ => (string.Empty, SignUpFailedMessage)
            });
            foreach (var (field, message) in accountErrors.Distinct())
                ModelState.AddModelError(field, message);
        }

        private void ClearSignUpPasswords()
        {
            ClearPostedPassword(nameof(CustomerSignUpInput.Password));
            ClearPostedPassword(nameof(CustomerSignUpInput.ConfirmPassword));
        }

        private void ClearPostedPassword(string key) =>
            ModelState.SetModelValue(key, new ValueProviderResult(string.Empty));

        [HttpPost]
        [ValidateAntiForgeryToken]
        [ActionName("SignOut")]
        [AllowPublicDemoPost]
        public async Task<IActionResult> SignOutCustomer()
        {
            await signInManager.SignOutAsync();
            return RedirectToAction(nameof(Index));
        }
    }
}
