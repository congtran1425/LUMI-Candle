using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    [Fact]
    public async Task Password_fields_include_hold_to_reveal_controls_on_customer_and_admin_login_pages()
    {
        using var factory = CreateDatabaseFactory().WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        foreach (var (path, label) in new[]
        {
            ("/Home/SignIn", "Xem mật khẩu"),
            ("/Home/SignUp", "Xem mật khẩu"),
            ("/Admin/Login", "Xem mật khẩu quản trị")
        })
        {
            var html = WebUtility.HtmlDecode(await client.GetStringAsync(path));
            Assert.Contains("data-password-peek", html, StringComparison.Ordinal);
            Assert.Contains("aria-controls=\"Password\"", html, StringComparison.Ordinal);
            Assert.Contains($"aria-label=\"{label}\"", html, StringComparison.Ordinal);
            Assert.Contains("/js/password-peek.js", html, StringComparison.Ordinal);
            if (path == "/Home/SignUp")
            {
                Assert.Contains("aria-controls=\"ConfirmPassword\"", html, StringComparison.Ordinal);
                Assert.Contains("aria-label=\"Xem mật khẩu xác nhận\"", html, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("/Home/SignIn")]
    [InlineData("/Home/SignUp")]
    public async Task Account_forms_use_Vietnamese_for_browser_and_server_validation(string path)
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        var page = WebUtility.HtmlDecode(await client.GetStringAsync(path));
        var token = ReadAntiforgeryToken(page);
        Assert.Contains("data-val-required=\"Vui lòng nhập email.\"", page, StringComparison.Ordinal);
        Assert.Contains("data-val-email=\"Vui lòng nhập địa chỉ email hợp lệ.\"", page, StringComparison.Ordinal);
        Assert.Contains("data-val-minlength=\"Mật khẩu phải có ít nhất 6 ký tự.\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("field is required", page, StringComparison.Ordinal);

        using var empty = await PostWithToken(client, path, token,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = "", ["Password"] = "" }));
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        var errors = WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync());
        Assert.Contains(">Vui lòng nhập email.</span>", errors, StringComparison.Ordinal);
        Assert.Contains(">Vui lòng nhập mật khẩu.</span>", errors, StringComparison.Ordinal);
        if (path == "/Home/SignUp")
        {
            Assert.Contains("data-val-required=\"Vui lòng nhập số điện thoại.\"", page, StringComparison.Ordinal);
            Assert.Contains(">Vui lòng nhập họ và tên.</span>", errors, StringComparison.Ordinal);
            Assert.Contains(">Vui lòng nhập số điện thoại.</span>", errors, StringComparison.Ordinal);
            Assert.Contains(">Vui lòng nhập lại mật khẩu.</span>", errors, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Registration_shows_all_missing_password_requirements_in_Vietnamese()
    {
        using var factory = CreateDatabaseFactory();
        using var client = factory.CreateClient();
        const string path = "/Home/SignUp";
        var token = ReadAntiforgeryToken(await client.GetStringAsync(path));
        using var response = await PostWithToken(client, path, token,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Name"] = "Khách hàng",
                ["Email"] = $"validation-{Guid.NewGuid():N}@example.com",
                ["Phone"] = TestRegistrationPhone(),
                ["Password"] = "onlyletters",
                ["ConfirmPassword"] = "onlyletters"
            }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(">Mật khẩu cần có chữ hoa và chữ số.</span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Passwords must", html, StringComparison.Ordinal);
    }
}
