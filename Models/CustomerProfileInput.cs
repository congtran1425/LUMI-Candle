using System.ComponentModel.DataAnnotations;

namespace LUMI_Candle.Models;

public sealed class CustomerProfileInput
{
    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [StringLength(100, ErrorMessage = "Họ và tên không được vượt quá 100 ký tự.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(24, ErrorMessage = "Số điện thoại không được vượt quá 24 ký tự.")]
    [RegularExpression(@"^\s*\+?(?:[\s().-]*[0-9]){7,15}[\s().-]*$",
        ErrorMessage = "Vui lòng nhập số điện thoại hợp lệ (7–15 chữ số).")]
    public string? Phone { get; set; }

    [StringLength(300, ErrorMessage = "Địa chỉ không được vượt quá 300 ký tự.")]
    public string? Address { get; set; }

    public string Email { get; set; } = string.Empty;
}
