using System.Text.RegularExpressions;

namespace LUMI_Candle.Services;

public static partial class PhoneNumber
{
    public const string InvalidMessage = "Số điện thoại không hợp lệ (10 số, bắt đầu bằng 0).";
    public const string DuplicateMessage = "Số điện thoại này đã được dùng cho một tài khoản khác. Vui lòng liên hệ LUMI.";

    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        var compact = Separators().Replace(input, string.Empty);
        if (compact.StartsWith("+84", StringComparison.Ordinal))
            compact = "0" + compact[3..];
        else if (compact.StartsWith("84", StringComparison.Ordinal))
            compact = "0" + compact[2..];

        return VietnameseNumber().IsMatch(compact) ? compact : null;
    }

    [GeneratedRegex(@"[\s.()\-]")]
    private static partial Regex Separators();

    [GeneratedRegex(@"\A0[0-9]{9}\z")]
    private static partial Regex VietnameseNumber();
}
