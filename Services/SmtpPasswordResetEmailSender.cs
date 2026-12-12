using System.Net;
using System.Net.Mail;

namespace LUMI_Candle.Services;

public sealed class SmtpPasswordResetEmailSender(IConfiguration configuration) : IPasswordResetEmailSender
{
    public async Task SendAsync(string recipient, string resetUrl, CancellationToken cancellationToken = default)
    {
        var host = configuration["Email:Smtp:Host"];
        var from = configuration["Email:Smtp:From"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
            throw new InvalidOperationException("Password reset email delivery is not configured.");

        var port = configuration.GetValue("Email:Smtp:Port", 587);
        using var message = new MailMessage(from, recipient)
        {
            Subject = "Đặt lại mật khẩu LUMI Candle",
            Body = $"Bạn vừa yêu cầu đặt lại mật khẩu. Liên kết có hiệu lực trong 1 giờ:\n\n{resetUrl}\n\nNếu bạn không yêu cầu, hãy bỏ qua email này.",
            IsBodyHtml = false
        };

        using var client = new SmtpClient(host, port)
        {
            EnableSsl = configuration.GetValue("Email:Smtp:EnableSsl", true),
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        var username = configuration["Email:Smtp:Username"];
        var password = configuration["Email:Smtp:Password"];
        if (!string.IsNullOrWhiteSpace(username))
            client.Credentials = new NetworkCredential(username, password);

        cancellationToken.ThrowIfCancellationRequested();
        await client.SendMailAsync(message, cancellationToken);
    }
}
