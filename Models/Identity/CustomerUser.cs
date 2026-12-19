using Microsoft.AspNetCore.Identity;

namespace LUMI_Candle.Models.Identity;

public sealed class CustomerUser : IdentityUser
{
    public required string DisplayName { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSignInAt { get; set; }
    public string? LockReason { get; set; }
    public DateTime? LockedAt { get; set; }
    public string? LockedByUserId { get; set; }
}
