# Issue #9: Customer profile

The Customer profile screen is backed by `CustomerProfiles`, keyed by `UserId` and linked to `AspNetUsers` with a cascading foreign key. It stores the customer's name, phone, and shipping address. The login email is displayed read-only. Each request gets the profile for the signed-in user through the Customer authorization policy; profile data is never selected by a client-supplied user id.

The profile page supports viewing, editing, saving, and cancelling edits. Invalid server-side input is returned in the edit form with posted values intact. MVC form antiforgery validation is enabled. Historical order recipient fields remain order snapshots and are not changed when a customer updates their profile.

## Migration and verification

Apply the new migration to a new or existing database after the migrations from issue #8:

```sh
dotnet ef database update
dotnet build --no-restore
```

The SQL-backed integration suite requires an isolated SQL Server database. Set `ConnectionStrings__DefaultConnection` as described in `DB_V1_SETUP_AND_TESTING.md`, apply migrations, then run:

```sh
dotnet test tests/DatabaseV1.WebIntegration/DatabaseV1.WebIntegration.csproj
```

Local verification for this change: `dotnet build --no-restore` succeeds with 0 warnings and 0 errors; the SQL-backed integration suite was not run in this environment.
