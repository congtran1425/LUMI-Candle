using LUMI_Candle.Models;
using LUMI_Candle.Models.Identity;
using LUMI_Candle.Services.Customers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace LUMI_Candle.Controllers;

[Route("Admin/Customers")]
[Authorize(Policy = AdminAccessOptions.Policy, Roles = AdminAccessOptions.Role)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminCustomerController(AdminCustomerService customers, UserManager<CustomerUser> users) : Controller
{
    [HttpGet("")]
    public IActionResult Index() => View();

    [HttpGet("Data")]
    public async Task<IActionResult> Data(string? tab, string? q, string? sort, int page = 1,
        CancellationToken cancellationToken = default) =>
        Ok(await customers.GetPageAsync(tab, q, sort, page, cancellationToken));

    [HttpGet("Data/{userId}")]
    public async Task<IActionResult> Detail(string userId, CancellationToken cancellationToken)
    {
        var detail = await customers.GetDetailAsync(userId, cancellationToken);
        return detail is null ? NotFound() : Ok(detail);
    }

    [HttpPost("Data/{userId}/Lock")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Lock(string userId, [FromBody] LockCustomerInput? input,
        CancellationToken cancellationToken) => LockResult(await customers.SetLockAsync(
            userId, users.GetUserId(User), true, input?.Reason, cancellationToken));

    [HttpPost("Data/{userId}/Unlock")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(string userId, CancellationToken cancellationToken) =>
        LockResult(await customers.SetLockAsync(userId, users.GetUserId(User), false, null, cancellationToken));

    private IActionResult LockResult(AdminCustomerLockResult result) => result switch
    {
        AdminCustomerLockResult.Updated => Ok(new { success = true }),
        AdminCustomerLockResult.Missing => NotFound(),
        AdminCustomerLockResult.InvalidReason => BadRequest(new { message = "Lý do khóa phải có từ 5 đến 300 ký tự." }),
        AdminCustomerLockResult.Forbidden => BadRequest(new { message = "Không thể thay đổi trạng thái tài khoản này." }),
        _ => Conflict(new { message = "Tài khoản vừa thay đổi. Vui lòng tải lại chi tiết." })
    };

    public sealed record LockCustomerInput(string? Reason);
}
