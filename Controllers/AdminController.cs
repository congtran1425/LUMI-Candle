using System.Security.Claims;
using LUMI_Candle.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LUMI_Candle.Controllers;

[Route("Admin")]
[Authorize(Policy = AccessPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminController(IWebHostEnvironment environment, AdminAccessOptions adminAccess) : Controller
{
    public const string AuthenticationScheme = "LumiAdminDemo";
    public const string AccessPolicy = "LumiAdminAccess";

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (!environment.IsDevelopment())
        {
            context.Result = NotFound();
            return;
        }

        var action = context.ActionDescriptor.RouteValues["action"];
        if (!adminAccess.RequireAuthentication && action is nameof(Login) or nameof(Logout))
        {
            context.Result = RedirectToAction(nameof(Dashboard));
        }
    }

    [AllowAnonymous]
    [HttpGet("Login")]
    public IActionResult Login(string? returnUrl)
    {
        return View(new AdminLoginModel(null, returnUrl));
    }

    [AllowAnonymous]
    [HttpPost("Login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(string? username, string? password, string? returnUrl)
    {
        if (username?.Trim() != "admin" || password != "lumi123")
        {
            ModelState.AddModelError(string.Empty, "Tên đăng nhập hoặc mật khẩu không chính xác.");
            return View(new AdminLoginModel(username, returnUrl));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], AuthenticationScheme);
        await HttpContext.SignInAsync(AuthenticationScheme, new ClaimsPrincipal(identity));

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Dashboard));
    }

    [HttpPost("Logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet("")]
    [HttpGet("Dashboard")]
    public IActionResult Dashboard() => View();

    [HttpGet("Products")]
    public IActionResult Products() => View();

    [HttpGet("Orders")]
    public IActionResult Orders() => View();
}
