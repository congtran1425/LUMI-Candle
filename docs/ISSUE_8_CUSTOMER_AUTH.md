# Issue #8: Customer authentication

## Deployment

The EF Core migration `20261212111806_CustomerIdentity` adds the seven ASP.NET Core Identity tables to the Database V1 schema. It preserves existing catalog and order rows. The migration creates a filtered unique SQL Server index named `EmailIndex` on `AspNetUsers.NormalizedEmail`; Identity's normalizer stores emails in normalized form before lookup and insertion.

Apply all pending migrations to either a new database or an existing Database V1 database:

```powershell
dotnet tool restore
dotnet ef database update
```

The application does not apply migrations automatically at startup. The `SeedCustomerRole` migration creates the `Customer` role before the first registration, including in databases that already applied `CustomerIdentity`. Registration assigns the existing role before creating the session.

## Routes

| Verb | Route | Behavior |
| --- | --- | --- |
| GET | `/Home/SignUp` | Render the Customer registration form. |
| POST | `/Home/SignUp` | Validate and create an Identity account, assign `Customer`, and sign in. |
| GET | `/Home/SignIn` | Render the sign-in form; accepts an optional local `returnUrl`. |
| POST | `/Home/SignIn` | Sign in by email and password; invalid credentials share one message. |
| POST | `/Home/SignOut` | End the Identity application cookie session. Antiforgery is required. |
| GET | `/Home/Profile` | Example Customer-only route protected by the `Customer` policy. |

MVC POST forms emit antiforgery tokens. Invalid registration values return the same view with field-level errors. The email and display name remain available for correction; passwords are not repopulated. Redirects accept only local URLs.

## Identity contract for the Customer profile work

- Identity application cookie scheme: `Identity.Application` (`IdentityConstants.ApplicationScheme`).
- Role name: `Customer`; authorization policy: `Customer` (`CustomerAccountDefaults.Policy`).
- Use `[Authorize(Policy = CustomerAccountDefaults.Policy)]` for Customer-only endpoints.
- Read the account id from `UserManager<CustomerUser>.GetUserId(User)` or the `ClaimTypes.NameIdentifier` claim. The profile table can use this string as its foreign key to `AspNetUsers.Id`.
- Customer identity is independent of COD checkout. Guest checkout remains available, and each order continues to retain its recipient name, phone, and shipping address as order-time snapshots.

## Verification

The SQL-backed web integration suite covers registration, missing-token rejection, case-insensitive duplicate email rejection, invalid fields, password hashing, role assignment, password clearing on error, a fresh app instance signing in from persisted SQL data, generic bad-credential feedback, safe redirects, Customer-only profile access, and POST logout. Apply the migrations to an isolated SQL Server database before running the suite:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=<disposable-db>;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
dotnet test .\tests\DatabaseV1.WebIntegration\DatabaseV1.WebIntegration.csproj
```

The suite checks that the migrated database already has the `Customer` role and that simultaneous registrations each receive it. It also covers the existing guest COD integration flow.
