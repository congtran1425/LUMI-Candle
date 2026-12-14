namespace LUMI_Candle.Models;

public sealed class CustomerChatLinks(IConfiguration configuration)
{
    public string? FacebookUrl { get; } = ReadAccountLink(configuration["CustomerChat:FacebookUrl"], "facebook.com", "www.facebook.com");
    public string? MessengerUrl { get; } = ReadAccountLink(configuration["CustomerChat:MessengerUrl"], "m.me");
    public string? ZaloUrl { get; } = ReadZaloLink(configuration["CustomerChat:ZaloUrl"]);
    public string? FacebookContactUrl => FacebookUrl ?? MessengerUrl;
    public bool UsesMessenger => FacebookUrl is null && MessengerUrl is not null;
    public bool HasChannels => FacebookContactUrl is not null || ZaloUrl is not null;

    private static string? ReadAccountLink(string? value, params string[] hosts)
    {
        var uri = ReadHttpsLink(value);
        return uri is not null &&
               hosts.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase) &&
               IsAccount(uri.AbsolutePath.Trim('/'))
            ? uri.AbsoluteUri
            : null;
    }

    private static string? ReadZaloLink(string? value)
    {
        var uri = ReadHttpsLink(value);
        if (uri is null)
            return null;

        var host = uri.IdnHost.ToLowerInvariant();
        var path = uri.AbsolutePath.Trim('/');
        const string personalQrPrefix = "qr/p/";

        if (path.StartsWith(personalQrPrefix, StringComparison.Ordinal))
            return (host is "zalo.me" or "zaloapp.com") && IsAccount(path[personalQrPrefix.Length..])
                ? uri.AbsoluteUri
                : null;

        return host == "zalo.me" && IsAccount(path) ? uri.AbsoluteUri : null;
    }

    private static Uri? ReadHttpsLink(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
            ? uri
            : null;

    private static bool IsAccount(string value) =>
        value.Length > 0 && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');
}
