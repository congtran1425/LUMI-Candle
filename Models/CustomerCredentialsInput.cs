using System.ComponentModel.DataAnnotations;

namespace LUMI_Candle.Models;

public abstract class CustomerCredentialsInput
{
    [Required(ErrorMessage = "Vui lòng nhập email.")]
    [EmailAddress(ErrorMessage = "Vui lòng nhập địa chỉ email hợp lệ.")]
    [MaxLength(254, ErrorMessage = "Email không được vượt quá {1} ký tự.")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [MinLength(6, ErrorMessage = "Mật khẩu phải có ít nhất {1} ký tự.")]
    [MaxLength(128, ErrorMessage = "Mật khẩu không được vượt quá {1} ký tự.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";
}
