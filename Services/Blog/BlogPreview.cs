using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace LUMI_Candle.Services.Blog;

public sealed class BlogPreview(IDataProtectionProvider protection)
{
    private readonly ITimeLimitedDataProtector protector = protection.CreateProtector("Lumi.Blog.DraftPreview").ToTimeLimitedDataProtector();

    public string Create(int id, string? adminId) => protector.Protect($"{id}:{adminId}", TimeSpan.FromMinutes(20));

    public int? Read(string? token, string? adminId)
    {
        if (string.IsNullOrEmpty(token)) return null;
        try
        {
            var data = protector.Unprotect(token).Split(':', 2);
            return data.Length == 2 && data[1] == (adminId ?? "") && int.TryParse(data[0], out var id) ? id : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
