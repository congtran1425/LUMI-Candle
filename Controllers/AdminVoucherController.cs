using LUMI_Candle.Models;
using LUMI_Candle.Services.Vouchers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LUMI_Candle.Controllers;

[Route("Admin/Vouchers")]
[Authorize(Policy = AdminAccessOptions.Policy)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[AutoValidateAntiforgeryToken]
[RequestSizeLimit(16_384)]
public sealed class AdminVoucherController(AdminVoucherService vouchers) : Controller
{
    [HttpGet("")]
    public IActionResult Index() => View();

    [HttpGet("Data")]
    public async Task<IActionResult> Data(string? status, string? q, string? type, string? sort,
        int page = 1, CancellationToken cancellationToken = default) =>
        Ok(await vouchers.ListAsync(status, q, type, sort, page, cancellationToken));

    [HttpGet("Data/{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        var voucher = await vouchers.GetAsync(id, cancellationToken);
        return voucher is null ? NotFound() : Ok(voucher);
    }

    [HttpPost("Data")]
    public Task<IActionResult> Create([FromBody] AdminVoucherInput? input, CancellationToken cancellationToken) =>
        Save(null, input, cancellationToken);

    [HttpPost("Data/{id:int}")]
    public Task<IActionResult> Update(int id, [FromBody] AdminVoucherInput? input, CancellationToken cancellationToken) =>
        Save(id, input, cancellationToken);

    [HttpPost("Data/{id:int}/Toggle")]
    public Task<IActionResult> Toggle(int id, [FromBody] ToggleVoucher? input, CancellationToken cancellationToken) =>
        Change(async () =>
        {
            if (input is null || !ModelState.IsValid)
                return ValidationProblem(ModelState);
            await vouchers.ToggleAsync(id, input.IsActive, input.RowVersion, cancellationToken);
            return Ok(new { id });
        });

    [HttpPost("Data/{id:int}/Duplicate")]
    public Task<IActionResult> Duplicate(int id, CancellationToken cancellationToken) =>
        Change(async () => Ok(new { id = await vouchers.DuplicateAsync(id, cancellationToken) }));

    private Task<IActionResult> Save(int? id, AdminVoucherInput? input, CancellationToken cancellationToken) =>
        Change(async () =>
        {
            if (input is null || !ModelState.IsValid)
                return ValidationProblem(ModelState);

            var saved = await vouchers.SaveAsync(id, input, cancellationToken);
            return Ok(new { id = saved });
        });

    private async Task<IActionResult> Change(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (VoucherAdminConflictException exception)
        {
            return Conflict(new { message = exception.Message });
        }
        catch (VoucherAdminValidationException exception)
        {
            foreach (var (field, error) in exception.Errors)
                ModelState.AddModelError(field, error);
            return ValidationProblem(ModelState);
        }
    }

    public sealed record ToggleVoucher(bool IsActive, string? RowVersion);
}
