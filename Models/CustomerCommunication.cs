using System.ComponentModel.DataAnnotations;

namespace LUMI_Candle.Models;

public static class ContactTopics
{
    public static IReadOnlyDictionary<string, string> Labels { get; } = new Dictionary<string, string>
    {
        ["scent"] = "Tư vấn mùi hương",
        ["order"] = "Đặt hàng và thanh toán",
        ["shipping"] = "Giao hàng",
        ["returns"] = "Đổi trả",
        ["other"] = "Vấn đề khác"
    };
}

public sealed class ContactRequest
{
    public Guid RequestId { get; init; }

    [Required(ErrorMessage = "Vui lòng nhập họ và tên."), StringLength(100, ErrorMessage = "Họ và tên tối đa 100 ký tự.")]
    public string FullName { get; init; } = "";

    [Required(ErrorMessage = "Vui lòng nhập email liên hệ."), StringLength(254, ErrorMessage = "Email quá dài.")]
    public string Email { get; init; } = "";

    [Required(ErrorMessage = "Vui lòng chọn chủ đề."), StringLength(16, ErrorMessage = "Chủ đề không hợp lệ.")]
    public string Topic { get; init; } = "";

    [Required(ErrorMessage = "Vui lòng nhập nội dung lời nhắn."), StringLength(2000, ErrorMessage = "Lời nhắn tối đa 2.000 ký tự.")]
    public string Message { get; init; } = "";
}

public sealed class NewsletterRequest
{
    [Required(ErrorMessage = "Vui lòng nhập email của bạn."), StringLength(254, ErrorMessage = "Email quá dài.")]
    public string Email { get; init; } = "";
}

public sealed record ContactMessage(
    Guid RequestId, string FullName, string Email, string Topic, string Message, DateTimeOffset ReceivedAt);

public sealed record NewsletterSubscription(string EmailKey, string Email, DateTimeOffset RegisteredAt);

public sealed record CustomerInbox(
    IReadOnlyList<ContactMessage> Messages, IReadOnlyList<NewsletterSubscription> Subscriptions);
