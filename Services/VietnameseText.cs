using System.Globalization;
using System.Text;

namespace LUMI_Candle.Services;

internal static class VietnameseText
{
    public static string WithoutDiacritics(string value)
    {
        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var normalized = new StringBuilder(decomposed.Length);

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                normalized.Append(character == 'đ' ? 'd' : character);
        }

        return normalized.ToString().Normalize(NormalizationForm.FormC);
    }
}
