using LUMI_Candle.Models;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using System.Globalization;

namespace LUMI_Candle.Controllers
{
    public class HomeController(
        ICustomerCatalogService customerCatalog,
        IOrderService orderService,
        IConfiguration configuration) : Controller
    {
        public IActionResult Index()
        {
            return View();
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [HttpGet]
        public IActionResult Contact()
        {
            return View();
        }

        [HttpGet]
        public IActionResult About()
        {
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> Products(CancellationToken cancellationToken)
        {
            var products = configuration.GetValue("Database:UseCustomerCatalog", true)
                ? await customerCatalog.GetActiveProductsAsync(cancellationToken)
                : CustomerCatalog.Products;
            return View(products);
        }

        [HttpGet]
        public async Task<IActionResult> ProductDetail(int? id, CancellationToken cancellationToken)
        {
            var productId = id ?? 1;
            var product = configuration.GetValue("Database:UseCustomerCatalog", true)
                ? await customerCatalog.GetActiveProductAsync(productId, cancellationToken)
                : CustomerCatalog.Products.FirstOrDefault(item => item.Id == productId);
            return ModelState.IsValid && product is not null ? View(product) : NotFound();
        }

        [HttpGet]
        public IActionResult Cart()
        {
            ViewData["UseDatabaseCheckout"] = UseDatabaseCheckout;
            return View();
        }

        [HttpGet]
        public IActionResult Profile() => View();

        [HttpGet]
        public IActionResult Checkout()
        {
            ViewData["UseDatabaseCheckout"] = UseDatabaseCheckout;
            return View();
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
                Variants = product.Variants.Select(variant => new
                {
                    variant.Id,
                    variant.Name,
                    Price = variant.Price.ToString("0", CultureInfo.InvariantCulture),
                    variant.Stock
                })
            }));
        }

        private bool UseDatabaseCheckout => configuration.GetValue("Database:UseCustomerCheckout", false);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Checkout(
            [FromBody] CustomerCheckoutSubmission submission,
            CancellationToken cancellationToken)
        {
            if (submission is null || !ModelState.IsValid || submission.Items.Any(item => item is null))
                return ValidationProblem(ModelState);

            try
            {
                var order = await orderService.CreateCodOrderAsync(new CheckoutOrderRequest(
                    submission.CheckoutRequestId,
                    submission.RecipientName,
                    submission.Phone,
                    submission.ShippingAddress,
                    submission.Items.Select(item => new CheckoutOrderLine(item.VariantId, item.Quantity, item.ExpectedUnitPrice)).ToArray(),
                    submission.Note,
                    submission.ReplayOnly), cancellationToken);

                return Ok(new
                {
                    order.OrderId,
                    order.OrderCode,
                    order.Subtotal,
                    subtotalText = order.Subtotal.ToString("0", CultureInfo.InvariantCulture),
                    order.ShippingFee,
                    order.TotalAmount,
                    order.Status
                });
            }
            catch (InsufficientStockException)
            {
                return Conflict(new { code = "insufficient_stock", message = "Giá hoặc tồn kho của một sản phẩm đã thay đổi. Vui lòng kiểm tra lại giỏ hàng." });
            }
            catch (CheckoutPriceChangedException)
            {
                return Conflict(new { code = "price_changed", message = "Giá bán vừa thay đổi. Vui lòng xem lại giá mới trước khi đặt hàng." });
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

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }

        [HttpGet]
        public IActionResult SignIn() => View();

        [HttpGet]
        public IActionResult SignUp() => View();
    }
}
