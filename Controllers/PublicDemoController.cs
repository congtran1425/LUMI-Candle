using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LUMI_Candle.Controllers;

[Route("Admin/Demo")]
[Authorize(Policy = PublicDemoAccess.AnalyticsPolicy)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PublicDemoController(TimeProvider clock) : Controller
{
    [HttpGet]
    public IActionResult Analytics(int? days)
    {
        var period = days is { } value && AdminAnalyticsPage.Periods.Contains(value) ? value : 30;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).Date);
        PublicDemoOrder[] sample =
        [
            new("DEMO-006", "Midnight Lavender", today, 219_000, OrderStatuses.Pending),
            new("DEMO-005", "Sunny Yuzu & Bergamot", today.AddDays(-2), 199_000, OrderStatuses.Processing),
            new("DEMO-004", "Warm Vanilla Bean", today.AddDays(-4), 209_000, OrderStatuses.Completed),
            new("DEMO-003", "Discovery Mini Gift Set", today.AddDays(-8), 429_000, OrderStatuses.Completed),
            new("DEMO-002", "Velvet Damask Rose", today.AddDays(-17), 249_000, OrderStatuses.Shipping),
            new("DEMO-001", "Midnight Lavender", today.AddDays(-38), 219_000, OrderStatuses.Completed)
        ];
        return View(new PublicDemoDashboard(period, sample.Where(order => order.Date > today.AddDays(-period)).ToArray()));
    }
}
