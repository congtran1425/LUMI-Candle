# Issue #10: Admin authentication and authorization

## Authorization contract

- Admin uses the ASP.NET Core Identity application cookie (`Identity.Application`), shared with Customer sign-in.
- The required role is `Admin`; the policy name is `LumiAdminAccess` (`AdminAccessOptions.Policy`).
- `AdminController` applies that policy to every page and data action. Its only anonymous actions are `GET/POST /Admin/Login`.
- Unauthenticated requests under `/Admin` go to `/Admin/Login` with a local return URL. An authenticated Customer without the Admin role receives HTTP 403. All state-changing product/order actions keep antiforgery validation. `POST /Admin/Logout` signs out the Identity application cookie.
- Customer self-registration only assigns the `Customer` role. No HTTP endpoint can grant Admin.

## Development and deployment behavior

In Development, `Admin:RequireAuthentication=false` keeps the current local demo behavior. Setting it to `true` exercises the real Identity Admin login. Outside Development, authentication and the Admin role are always required even if `Admin:RequireAuthentication=false` is supplied.

The application does not apply migrations at startup. Apply the existing Identity migrations before provisioning:

```powershell
dotnet tool restore
dotnet ef database update
```

Provision a new Admin account once with environment configuration kept outside source control. This command creates the Admin role if needed, creates the account with the Identity password hasher, and assigns the role. It refuses to promote an existing Customer account; choose a new, unused Admin email. The command is idempotent for an account already in the Admin role.

```powershell
$env:Admin__Bootstrap__Email = Read-Host "Admin email"
$bootstrapPassword = Read-Host "Admin password" -AsSecureString
$env:Admin__Bootstrap__Password = [System.Net.NetworkCredential]::new("", $bootstrapPassword).Password
dotnet run -- --provision-admin
Remove-Item Env:Admin__Bootstrap__Password
Remove-Item Env:Admin__Bootstrap__Email
Remove-Variable bootstrapPassword
```

For deployed environments, store `Admin__Bootstrap__Email`, `Admin__Bootstrap__Password`, and `ConnectionStrings__DefaultConnection` in the hosting provider's secret configuration. Run the one-time provisioning command with those values, then remove the bootstrap password secret. No credentials belong in `appsettings*.json` or the repository.

## Verification

`tests/DatabaseV1.WebIntegration/AdminAuthorizationTests.cs` exercises deployment mode with the demo bypass explicitly set to `false`, Customer denial for pages and APIs, Admin provisioning without Customer promotion, Admin sign-in, Dashboard and Support access, product create/update, order confirmation, and POST logout. It also checks that the Development demo bypass remains available. Run against a disposable SQL Server database after migrations:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=<disposable-db>;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
dotnet test .\tests\DatabaseV1.WebIntegration\DatabaseV1.WebIntegration.csproj
```

**Executed result:** all migrations applied successfully to the new isolated LocalDB `LumiCandleIssue10_20261212`. The focused Admin authorization test passed, and the full web integration suite passed **10 tests, 0 failed** on that database.
