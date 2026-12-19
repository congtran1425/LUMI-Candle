using LUMI_Candle.Models;
using LUMI_Candle.Services.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Controllers;

[Authorize(Policy = AdminAccessOptions.Policy)]
[AutoValidateAntiforgeryToken]
[Route("Admin/Catalog")]
public sealed class AdminCatalogController(CatalogTaxonomyService taxonomy) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? tab, CancellationToken token) =>
        View(await taxonomy.GetPageAsync(tab == "scent-groups"
            ? CatalogTaxonomyType.ScentGroups : CatalogTaxonomyType.Categories, token));

    [HttpGet("{type}")]
    public async Task<IActionResult> List(string type, CancellationToken token) =>
        Parse(type) is { } kind ? Ok(await taxonomy.ListAsync(kind, token)) : NotFound();

    [HttpPost("{type}")]
    [HttpPost("{type}/{id:int}")]
    public Task<IActionResult> Save(string type, int? id, [FromBody] CatalogTaxonomyInput? input, CancellationToken token) =>
        input is null || !ModelState.IsValid ? Task.FromResult<IActionResult>(ValidationProblem(ModelState))
            : MutateAsync(type, kind => taxonomy.SaveAsync(kind, id, input, token));

    [HttpPost("{type}/{id:int}/Toggle")]
    public Task<IActionResult> Toggle(string type, int id, CancellationToken token) =>
        MutateAsync(type, kind => taxonomy.ToggleAsync(kind, id, token));

    [HttpPost("{type}/{id:int}/Delete")]
    public Task<IActionResult> Delete(string type, int id, CancellationToken token) =>
        MutateAsync(type, kind => taxonomy.DeleteAsync(kind, id, token));

    [HttpPost("{type}/Reorder")]
    public Task<IActionResult> Reorder(string type, [FromBody] CatalogTaxonomyOrder? input, CancellationToken token) =>
        !ModelState.IsValid ? Task.FromResult<IActionResult>(ValidationProblem(ModelState))
            : MutateAsync(type, kind => taxonomy.ReorderAsync(kind, input?.Ids, token));

    private async Task<IActionResult> MutateAsync(string type, Func<CatalogTaxonomyType, Task> mutate)
    {
        if (Parse(type) is not { } kind) return NotFound();
        try
        {
            await mutate(kind);
            return Ok(new { saved = true });
        }
        catch (CatalogTaxonomyException exception)
        {
            return StatusCode(exception.StatusCode, new { message = exception.Message });
        }
        catch (DbUpdateConcurrencyException exception)
        {
            return Conflict(new { message = exception.Message });
        }
    }

    private static CatalogTaxonomyType? Parse(string value) => value switch
    {
        "categories" => CatalogTaxonomyType.Categories,
        "scent-groups" => CatalogTaxonomyType.ScentGroups,
        _ => null
    };
}
