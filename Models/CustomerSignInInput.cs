namespace LUMI_Candle.Models;

public sealed class CustomerSignInInput : CustomerCredentialsInput
{
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}
