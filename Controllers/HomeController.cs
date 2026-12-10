using LUMI_Candle.Models;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

namespace LUMI_Candle.Controllers
{
    public class HomeController : Controller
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
        public IActionResult SignIn() => View();

        [HttpGet]
        public IActionResult SignUp() => View();

        [HttpGet]
        public IActionResult Products() => View(CustomerCatalog.Products);

        [HttpGet]
        public IActionResult ProductDetail(int? id)
        {
            var product = CustomerCatalog.Products.FirstOrDefault(item => item.Id == (id ?? 1));
            return ModelState.IsValid && product is not null ? View(product) : NotFound();
        }

        [HttpGet]
        public IActionResult Cart() => View();

        [HttpGet]
        public IActionResult Checkout() => View();

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
