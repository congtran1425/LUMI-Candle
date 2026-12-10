using LUMI_Candle.Models;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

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
        public IActionResult Cart() => View();

        [HttpGet]
        public IActionResult Checkout()
        {
            ViewData["UseDatabaseCheckout"] = configuration.GetValue("Database:UseCustomerCheckout", false);
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Checkout(
            [FromBody] CustomerCheckoutSubmission submission,
            CancellationToken cancellationToken)
        {
            if (submission is null || !ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                var order = await orderService.CreateCodOrderAsync(new CheckoutOrderRequest(
                    submission.CheckoutRequestId,
                    submission.RecipientName,
                    submission.Phone,
                    submission.ShippingAddress,
                    submission.Items.Select(item => new CheckoutOrderLine(item.VariantId, item.Quantity)).ToArray(),
                    submission.Note), cancellationToken);

                return Ok(new
                {
                    order.OrderId,
                    order.OrderCode,
                    order.Subtotal,
                    order.ShippingFee,
                    order.TotalAmount,
                    order.Status
                });
            }
            catch (InsufficientStockException)
            {
                return Conflict(new { code = "insufficient_stock", message = "Một sản phẩm đã hết hàng hoặc không còn đủ số lượng. Vui lòng kiểm tra lại giỏ hàng." });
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
    }
}
