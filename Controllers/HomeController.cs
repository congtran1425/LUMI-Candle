using LUMI_Candle.Models;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using System.Globalization;
using System.Text;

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
        public IActionResult Profile() => View();

        [HttpGet]
        public IActionResult Products() => View(CustomerCatalog.Products);

        [HttpGet]
        public IActionResult Search(string? q)
        {
            var query = q?.Trim() ?? string.Empty;
            var products = string.IsNullOrWhiteSpace(query)
                ? Array.Empty<CustomerProduct>()
                : CustomerCatalog.Products
                    .Where(product => MatchesSearch(product, query))
                    .ToArray();

            return View(new CustomerSearchViewModel(query, products, query.Length > 0));
        }

        private static bool MatchesSearch(CustomerProduct product, string query)
        {
            var searchableText = NormalizeSearchText(string.Join(" ",
                product.Name,
                product.Sku,
                product.ScentGroup,
                product.ScentLabel,
                product.Description,
                product.Notes.Top,
                product.Notes.Heart,
                product.Notes.Base));

            return NormalizeSearchText(query)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .All(term => searchableText.Contains(term, StringComparison.Ordinal));
        }

        private static string NormalizeSearchText(string value)
        {
            var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var normalized = new StringBuilder(decomposed.Length);

            foreach (var character in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                {
                    normalized.Append(character == 'đ' ? 'd' : character);
                }
            }

            return normalized.ToString().Normalize(NormalizationForm.FormC);
        }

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
