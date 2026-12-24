using System.Security.Claims;

namespace LUMI_Candle.Models;

public static class PublicDemoAccess
{
    public const string AdministratorRole = "PublicDemoAdmin";
    public const string CustomerRole = "PublicDemoCustomer";
    public const string AnalyticsPolicy = "LumiPublicDemoAnalytics";
    public const string AdministratorEmail = "admin-demo@lumi-candle.example";
    public const string CustomerEmail = "khach-demo@lumi-candle.example";

    public static bool IsDemo(ClaimsPrincipal principal) =>
        principal.IsInRole(AdministratorRole) || principal.IsInRole(CustomerRole);

    public static bool IsReservedEmail(string? email) =>
        string.Equals(email, AdministratorEmail, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(email, CustomerEmail, StringComparison.OrdinalIgnoreCase);
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowPublicDemoPostAttribute : Attribute;
