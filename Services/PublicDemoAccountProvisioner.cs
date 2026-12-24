using LUMI_Candle.Data;
using LUMI_Candle.Models;
using LUMI_Candle.Models.Identity;
using Microsoft.AspNetCore.Identity;

namespace LUMI_Candle.Services;

public sealed class PublicDemoAccountProvisioner(
    ApplicationDbContext db, UserManager<CustomerUser> users, RoleManager<IdentityRole> roles, TimeProvider clock)
{
    public const string Command = "--provision-public-demo";

    public async Task ProvisionAsync(string? administratorPassword, string? customerPassword)
    {
        if (string.IsNullOrWhiteSpace(administratorPassword) || string.IsNullOrWhiteSpace(customerPassword) ||
            administratorPassword == customerPassword)
            throw new InvalidOperationException("Provide different passwords for the two public demo accounts.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        await AddAsync(PublicDemoAccess.AdministratorEmail, "Quản trị dùng thử", administratorPassword,
            [PublicDemoAccess.AdministratorRole]);
        await AddAsync(PublicDemoAccess.CustomerEmail, "Khách dùng thử", customerPassword,
            [PublicDemoAccess.CustomerRole]);
        await transaction.CommitAsync();
    }

    private async Task AddAsync(string email, string name, string password, string[] accountRoles)
    {
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
        {
            var existingRoles = await users.GetRolesAsync(existing);
            if (!accountRoles.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(existingRoles) ||
                !await users.CheckPasswordAsync(existing, password))
                throw new InvalidOperationException("The reserved demo email already belongs to a different account or password.");
            return;
        }

        foreach (var role in accountRoles)
        {
            if (!await roles.RoleExistsAsync(role))
                EnsureSuccess(await roles.CreateAsync(new IdentityRole(role)));
        }

        var user = new CustomerUser
        {
            UserName = email, Email = email, DisplayName = name, CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        EnsureSuccess(await users.CreateAsync(user, password));
        EnsureSuccess(await users.AddToRolesAsync(user, accountRoles));
        EnsureSuccess(await users.SetLockoutEnabledAsync(user, false));
    }

    private static void EnsureSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Code)));
    }
}
