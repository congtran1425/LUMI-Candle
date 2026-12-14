using System.ComponentModel.DataAnnotations;

namespace LUMI_Candle.Models;

public sealed class CustomerSignUpInput : CustomerCredentialsInput
{
    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [MinLength(2, ErrorMessage = "Họ và tên phải có ít nhất {1} ký tự.")]
    [MaxLength(100, ErrorMessage = "Họ và tên không được vượt quá {1} ký tự.")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "Vui lòng nhập số điện thoại.")]
    [StringLength(24, ErrorMessage = "Số điện thoại không được vượt quá 24 ký tự.")]
    public string Phone { get; set; } = "";

    public string? ReturnUrl { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập lại mật khẩu.")]
    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    public string ConfirmPassword { get; set; } = "";
}
