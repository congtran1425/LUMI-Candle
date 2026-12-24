using LUMI_Candle.Models.Identity;
using LUMI_Candle.Models;
using Microsoft.AspNetCore.Identity;

namespace LUMI_Candle.Services;

public sealed class AdminAccountProvisioner(
    UserManager<CustomerUser> userManager,
    RoleManager<IdentityRole> roleManager)
{
    public const string ProvisionAdminArgument = "--provision-admin";

    public async Task<string> ProvisionAsync(string? configuredEmail, string? configuredPassword)
    {
        var email = configuredEmail?.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(configuredPassword))
            throw new InvalidOperationException(
                "Set Admin:Bootstrap:Email and Admin:Bootstrap:Password outside the repository before provisioning.");
        if (PublicDemoAccess.IsReservedEmail(email))
            throw new InvalidOperationException("A reserved demo email cannot be used for a production Admin account.");

        var existingUser = await userManager.FindByEmailAsync(email);
        if (existingUser is not null)
        {
            if (await userManager.IsInRoleAsync(existingUser, AdminAccessOptions.Role))
                return $"Admin account {email} already exists. No changes were made.";

            throw new InvalidOperationException(
                "The configured email already belongs to an account. Provision Admin with a new, unused email; existing Customer accounts are never promoted by this command.");
        }

        if (!await roleManager.RoleExistsAsync(AdminAccessOptions.Role))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole(AdminAccessOptions.Role));
            if (!roleResult.Succeeded && !await roleManager.RoleExistsAsync(AdminAccessOptions.Role))
                throw new InvalidOperationException("Could not create the Admin role: " + Describe(roleResult));
        }

        var displayName = email.Split('@', 2)[0];
        if (displayName.Length > 100)
            displayName = displayName[..100];

        var user = new CustomerUser
        {
            UserName = email,
            Email = email,
            DisplayName = displayName
        };
        var createResult = await userManager.CreateAsync(user, configuredPassword);
        if (!createResult.Succeeded)
            throw new InvalidOperationException("Could not create the Admin account: " + Describe(createResult));

        var roleAssignment = await userManager.AddToRoleAsync(user, AdminAccessOptions.Role);
        if (!roleAssignment.Succeeded)
        {
            await userManager.DeleteAsync(user);
            throw new InvalidOperationException("Could not assign the Admin role: " + Describe(roleAssignment));
        }

        return $"Created Admin account {email}. No password was written to application output.";
    }

    private static string Describe(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(error => error.Description));
}
