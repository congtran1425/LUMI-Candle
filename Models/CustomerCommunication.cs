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

    [Required(ErrorMessage = "Vui lòng nhập họ và tên."), StringLength(100)]
    public string FullName { get; init; } = "";

    [Required, StringLength(254)]
    public string Email { get; init; } = "";

    [Required(ErrorMessage = "Vui lòng chọn chủ đề."), StringLength(16)]
    public string Topic { get; init; } = "";

    [Required(ErrorMessage = "Vui lòng nhập nội dung lời nhắn."), StringLength(2000)]
    public string Message { get; init; } = "";
}

public sealed class NewsletterRequest
{
    [Required, StringLength(254)]
    public string Email { get; init; } = "";
}

public sealed record ContactMessage(
    Guid RequestId, string FullName, string Email, string Topic, string Message, DateTimeOffset ReceivedAt);

public sealed record NewsletterSubscription(string EmailKey, string Email, DateTimeOffset RegisteredAt);

public sealed record CustomerInbox(
    IReadOnlyList<ContactMessage> Messages, IReadOnlyList<NewsletterSubscription> Subscriptions);
