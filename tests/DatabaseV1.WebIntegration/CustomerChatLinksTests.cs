using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Theory]
    [InlineData("", "", "", null, false)]
    [InlineData("https://www.facebook.com/lumi-chat-preview", "", "https://zaloapp.com/qr/p/demo123", "facebook", true)]
    [InlineData("https://facebook.com/lumi-chat-preview", "https://m.me/lumi-chat-preview", "", "facebook", false)]
    [InlineData("", "https://m.me/lumi-chat-preview?ref=contact", "https://zalo.me/900000000001", "messenger", true)]
    [InlineData("", "https://m.me/lumi-chat-preview", "http://zalo.me/900000000001", "messenger", false)]
    [InlineData("https://www.facebook.com.example.org/lumi-chat-preview", "", "https://zalo.me/qr/p/demo123", null, true)]
    [InlineData("", "", "https://zaloapp.com/qr/g/demo123", null, false)]
    [InlineData("", "", "https://zaloapp.com.example.org/qr/p/demo123", null, false)]
    public async Task Customer_chat_shows_only_channels_with_configured_provider_links(
        string facebookUrl, string messengerUrl, string zaloUrl, string? facebookChannel, bool hasZalo)
    {
        using var factory = CreateDemoFactory().WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CustomerChat:FacebookUrl"] = facebookUrl,
                ["CustomerChat:MessengerUrl"] = messengerUrl,
                ["CustomerChat:ZaloUrl"] = zaloUrl
            })));
        using var client = factory.CreateClient();

        var home = await client.GetStringAsync("/Home/Index");
        var contact = await client.GetStringAsync("/Home/Contact");
        var hasChannels = facebookChannel is not null || hasZalo;
        foreach (var page in new[] { home, contact })
        {
            Assert.Equal(hasChannels, page.Contains("data-customer-chat-launcher", StringComparison.Ordinal));
            Assert.Equal(facebookChannel == "facebook", page.Contains("data-chat-channel=\"facebook\"", StringComparison.Ordinal));
            Assert.Equal(facebookChannel == "messenger", page.Contains("data-chat-channel=\"messenger\"", StringComparison.Ordinal));
            Assert.Equal(hasZalo, page.Contains("data-chat-channel=\"zalo\"", StringComparison.Ordinal));
            if (facebookChannel is not null)
            {
                var expectedUrl = facebookChannel == "facebook" ? facebookUrl : messengerUrl;
                Assert.Contains($"href=\"{expectedUrl}\"", page, StringComparison.Ordinal);
            }
            if (hasZalo)
                Assert.Contains($"href=\"{zaloUrl}\"", page, StringComparison.Ordinal);
        }

        Assert.Equal(hasChannels, contact.Contains("id=\"lumi-contact-chat-title\"", StringComparison.Ordinal));
        Assert.Contains("id=\"contact-form\"", contact, StringComparison.Ordinal);
    }
}
