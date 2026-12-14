namespace LUMI_Candle.Models.Database;

public sealed class CustomerProfile
{
    public required string UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? PhoneNormalized { get; set; }
    public string? ShippingAddress { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
