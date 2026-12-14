using System.Net;
using LUMI_Candle.Data;
using LUMI_Candle.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LUMI_Candle.WebIntegrationTests;

public sealed partial class CustomerAdminDatabaseFlowTests
{
    private static string TestRegistrationPhone() => $"0{Random.Shared.Next(100_000_000, 1_000_000_000)}";

    [Fact]
    public async Task Customer_phone_is_stored_unverified_and_cannot_be_reused_by_another_account()
    {
        using var factory = CreateDatabaseFactory();
        var options = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true };
        using var firstClient = factory.CreateClient(options);
        using var otherClient = factory.CreateClient(options);
        const string signUpPath = "/Home/SignUp";
        var firstEmail = $"phone-{Guid.NewGuid():N}@example.com";
        var otherEmail = $"phone-{Guid.NewGuid():N}@example.com";
        var phone = TestRegistrationPhone();
        var presented = $"+84 {phone[1..4]}.{phone[4..7]}.{phone[7..]}";
        var firstToken = ReadAntiforgeryToken(await firstClient.GetStringAsync(signUpPath));
        var otherToken = ReadAntiforgeryToken(await otherClient.GetStringAsync(signUpPath));

        Task<HttpResponseMessage> Register(HttpClient client, string token, string email, string input) =>
            PostWithToken(client, signUpPath, token, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Name"] = "Phone Test Customer",
                ["Email"] = email,
                ["Phone"] = input,
                ["Password"] = "StrongPass123",
                ["ConfirmPassword"] = "StrongPass123"
            }));

        using var invalid = await Register(firstClient, firstToken, firstEmail, "12345");
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains(PhoneNumber.InvalidMessage, WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()));
        using var registered = await Register(firstClient, firstToken, firstEmail, presented);
        Assert.Equal(HttpStatusCode.Redirect, registered.StatusCode);
        Assert.Equal("/Home/Orders", registered.Headers.Location?.OriginalString);

        using var duplicate = await Register(otherClient, otherToken, otherEmail, phone);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains(PhoneNumber.DuplicateMessage, WebUtility.HtmlDecode(await duplicate.Content.ReadAsStringAsync()));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(user => user.Email == firstEmail);
        var profile = await db.CustomerProfiles.SingleAsync(profile => profile.UserId == user.Id);
        Assert.Equal(presented, profile.Phone);
        Assert.Equal(phone, profile.PhoneNormalized);
        Assert.False(user.PhoneNumberConfirmed);
        Assert.False(await db.Users.AnyAsync(user => user.Email == otherEmail));

        var otherPhone = TestRegistrationPhone();
        using var otherRegistered = await Register(otherClient, otherToken, otherEmail, otherPhone);
        Assert.Equal(HttpStatusCode.Redirect, otherRegistered.StatusCode);
        var profileToken = ReadAntiforgeryToken(await otherClient.GetStringAsync("/Home/Profile"));
        using var edit = await PostWithToken(otherClient, "/Home/Profile", profileToken,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Name"] = "Phone Test Customer",
                ["Phone"] = phone
            }));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.Contains(PhoneNumber.DuplicateMessage, WebUtility.HtmlDecode(await edit.Content.ReadAsStringAsync()));
        var otherUserId = await db.Users.Where(user => user.Email == otherEmail).Select(user => user.Id).SingleAsync();
        Assert.Equal(otherPhone, await db.CustomerProfiles.Where(profile => profile.UserId == otherUserId)
            .Select(profile => profile.PhoneNormalized).SingleAsync());
    }
}
