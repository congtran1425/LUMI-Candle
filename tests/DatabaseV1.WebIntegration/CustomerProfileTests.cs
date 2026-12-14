using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Profile_cancel_after_rejected_edit_restores_the_saved_customer()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var email = $"profile-{Guid.NewGuid():N}@example.com";
        var token = ReadAntiforgeryToken(await client.GetStringAsync("/Home/SignUp"));
        using var registration = await PostWithToken(client, "/Home/SignUp", token,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Name"] = "New Customer",
                ["Email"] = email,
                ["Phone"] = TestRegistrationPhone(),
                ["Password"] = "StrongPass123",
                ["ConfirmPassword"] = "StrongPass123"
            }));
        Assert.Equal(HttpStatusCode.Redirect, registration.StatusCode);

        const string profileUrl = "/Home/Profile";
        var page = await client.GetStringAsync(profileUrl);
        Assert.Contains("type=\"tel\"", page, StringComparison.Ordinal);
        var profileToken = ReadAntiforgeryToken(page);
        Task<HttpResponseMessage> Save(string phone, string name, string address) =>
            PostWithToken(client, profileUrl, profileToken,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Name"] = name,
                    ["Email"] = email,
                    ["Phone"] = phone,
                    ["Address"] = address
                }));

        var savedPhone = "+84 " + TestRegistrationPhone()[1..];
        foreach (var phone in new[] { "", savedPhone })
        {
            using var saved = await Save(phone, "Saved Customer", "Saved Address");
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            var result = WebUtility.HtmlDecode(await client.GetStringAsync(profileUrl));
            Assert.Contains(phone == "" ? "Chưa cập nhật" : phone, result, StringComparison.Ordinal);
        }

        foreach (var phone in new[] { "1", "123456", "1234567", "123456789012345", "1234567890123456", "abc", "123-4567x" })
        {
            using var rejected = await Save(phone, "Draft Customer", "Draft Address");
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var editor = WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync());
            Assert.Contains("Số điện thoại không hợp lệ (10 số, bắt đầu bằng 0).", editor, StringComparison.Ordinal);
            Assert.Contains("Draft Customer", editor, StringComparison.Ordinal);
            Assert.Contains("Draft Address", editor, StringComparison.Ordinal);
            Assert.Contains($"value=\"{phone}\"", editor, StringComparison.Ordinal);

            var cancel = Regex.Match(editor, @"<a\b(?=[^>]*\bdata-profile-cancel\b)[^>]*\bhref=""([^""]+)""");
            Assert.True(cancel.Success, "Cancel must reload the saved profile.");
            var restored = WebUtility.HtmlDecode(await client.GetStringAsync(cancel.Groups[1].Value));
            Assert.Contains("Saved Customer", restored, StringComparison.Ordinal);
            Assert.Contains("Saved Address", restored, StringComparison.Ordinal);
            Assert.Contains(savedPhone, restored, StringComparison.Ordinal);
            Assert.DoesNotContain("Draft Customer", restored, StringComparison.Ordinal);
            Assert.DoesNotContain("Draft Address", restored, StringComparison.Ordinal);
        }
    }
}
