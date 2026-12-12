# Issue #9: Customer profile

The Customer profile screen is backed by `CustomerProfiles`, keyed by `UserId` and linked to `AspNetUsers` with a cascading foreign key. It stores the customer's name, phone, and shipping address. The login email is displayed read-only. Each request gets the profile for the signed-in user through the Customer authorization policy; profile data is never selected by a client-supplied user id.

The profile page supports viewing, editing, saving, and cancelling edits. The phone field is optional. When present, it must contain 7 to 15 digits within 24 characters. A leading +, spaces, parentheses, dots and hyphens are allowed. The browser and server use the same validation rule. A rejected submission keeps the draft editable. Cancel reloads the saved profile from the server. MVC form antiforgery validation is enabled. Historical order recipient fields remain order snapshots and are not changed when a customer updates their profile.

## Migration and verification

Run these commands from the repository root. The `CustomerProfiles` migration follows `AddCustomerCommunications` from PR #19. EF Core applies any earlier migrations automatically.

```sh
dotnet ef database update
dotnet build --no-restore
```

The SQL-backed integration suite requires an isolated SQL Server database. Set `ConnectionStrings__DefaultConnection` as described in `DB_V1_SETUP_AND_TESTING.md`, apply migrations, then run the following command.

```sh
dotnet test tests/DatabaseV1.WebIntegration/DatabaseV1.WebIntegration.csproj
```

## Verification on SQL Server LocalDB

- The build completed with zero warnings or errors. EF Core reported no pending model changes.
- All 9 web integration tests passed on a fresh database and on a database upgraded from PR #19. The upgrade preserved a test contact message and newsletter subscription.
- The profile regression test covers optional, formatted and invalid phone numbers, both digit limits, and cancellation after server validation fails.
- Chrome checks covered guest redirection, read-only email, two separate accounts, save and reload, cancellation before and after validation errors, and unchanged delivery details on a previous COD order. The profile fit both 320 px and 390 px screens.
