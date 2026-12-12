namespace LUMI_Candle.Services;

public interface IPasswordResetEmailSender
{
    Task SendAsync(string recipient, string resetUrl, CancellationToken cancellationToken = default);
}
