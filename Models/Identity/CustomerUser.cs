using Microsoft.AspNetCore.Identity;

namespace LUMI_Candle.Models.Identity;

public sealed class CustomerUser : IdentityUser
{
    public required string DisplayName { get; set; }
}
