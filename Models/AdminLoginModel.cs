using System.ComponentModel.DataAnnotations;

namespace LUMI_Candle.Models;

public sealed class AdminLoginModel
{
    [Required, EmailAddress, StringLength(254)]
    public string? Email { get; set; }

    [Required, StringLength(128)]
    [DataType(DataType.Password)]
    public string? Password { get; set; }

    public string? ReturnUrl { get; set; }
}
