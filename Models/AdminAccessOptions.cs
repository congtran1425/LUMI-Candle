namespace LUMI_Candle.Models;

public sealed record AdminAccessOptions(bool RequireAuthentication)
{
    public const string Role = "Admin";
    public const string Policy = "LumiAdminAccess";
}
