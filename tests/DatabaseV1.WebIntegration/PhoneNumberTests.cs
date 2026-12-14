using LUMI_Candle.Services;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed class PhoneNumberTests
{
    [Theory]
    [InlineData("0901 234 567", "0901234567")]
    [InlineData("+84 901.234.567", "0901234567")]
    [InlineData("84901234567", "0901234567")]
    [InlineData("(0901) 234-567", "0901234567")]
    [InlineData("090123456", null)]
    [InlineData("09012345678", null)]
    [InlineData("090123456x", null)]
    [InlineData(null, null)]
    public void Normalize_accepts_valid_phone_formats(string? input, string? expected) =>
        Assert.Equal(expected, PhoneNumber.Normalize(input));
}
