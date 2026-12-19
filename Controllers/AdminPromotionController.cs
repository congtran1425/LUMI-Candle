using LUMI_Candle.Services;
using LUMI_Candle.Services.Promotions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[Route("Admin/Promotions")]
[Authorize(Policy = AdminController.AccessPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminPromotionController(AdminPromotionService promotions) : Controller
{
    [HttpGet]
    public IActionResult Index() => View();

    [HttpGet("Data")]
    public async Task<IActionResult> Data(string? status, string? kind, string? q, CancellationToken ct) =>
        Ok(await promotions.ListAsync(status, kind, q, ct));

    [HttpGet("Data/{id:int}")]
    public Task<IActionResult> Details(int id, CancellationToken ct) => RunAsync(() => promotions.DetailsAsync(id, ct));

    [HttpGet("Variants")]
    public async Task<IActionResult> Variants(string? q, int? categoryId, int? scentGroupId, int? excludePromotionId,
        DateTimeOffset? startsAt, DateTimeOffset? endsAt, string? kind, CancellationToken ct) =>
        Ok(await promotions.VariantsAsync(q, categoryId, scentGroupId, excludePromotionId, startsAt, endsAt, kind, ct));

    [HttpPost("Data")]
    [HttpPost("Data/{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Save(int? id, [FromBody] PromotionInput? input, CancellationToken ct) =>
        input is not null && ModelState.IsValid
            ? RunAsync(async () => new { Id = await promotions.SaveAsync(id, input, ct) })
            : Task.FromResult<IActionResult>(ValidationProblem(ModelState));

    [HttpPost("Data/{id:int}/Toggle")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Toggle(int id, [FromBody] PromotionToggle? input, CancellationToken ct) =>
        input is not null && ModelState.IsValid
            ? RunAsync(async () => new { Id = await promotions.ToggleAsync(id, input, ct) })
            : Task.FromResult<IActionResult>(ValidationProblem(ModelState));

    [HttpPost("Data/{id:int}/Duplicate")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Duplicate(int id, CancellationToken ct) =>
        RunAsync(async () => new { Id = await promotions.DuplicateAsync(id, ct) });

    [HttpPost("Validate")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Validate(int? id, [FromBody] PromotionInput? input, CancellationToken ct) =>
        input is not null && ModelState.IsValid
            ? RunAsync(async () =>
            {
                await promotions.ValidateAsync(id, input, ct);
                return new { Valid = true };
            })
            : Task.FromResult<IActionResult>(ValidationProblem(ModelState));

    private async Task<IActionResult> RunAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return Ok(await action());
        }
        catch (PromotionValidationException error)
        {
            return BadRequest(new { error.Message, error.Errors });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { Message = "Chương trình đã được cập nhật. Tải lại dữ liệu rồi thử lại." });
        }
        catch (CheckoutBusyException)
        {
            return Conflict(new { Message = "Hệ thống đang chốt giá. Vui lòng thử lại." });
        }
    }
}
