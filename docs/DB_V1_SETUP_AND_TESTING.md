# Database v1 setup and testing

## Requirements

- .NET 10 SDK (the project targets `net10.0`).
- SQL Server 2019 or later, or SQL Server LocalDB on Windows for development.
- EF Core tools 10.0.0. The repository pins `dotnet-ef` in `.config/dotnet-tools.json`.

## Configure the connection

The checked-in development default is password-free Windows LocalDB:

```text
Server=(localdb)\MSSQLLocalDB;Database=LumiCandleDb;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True
```

For another local SQL Server, edit the unsecret development connection string or set an environment variable. For example, use the following shape with your own trusted server/database values; do not put a real password in source control:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=<server>;Database=LumiCandleDb;..."
```

For SQL authentication, keep the full connection string in a secret store or environment variable and never commit credentials. `appsettings.json` is only a local development default, not a production secret store.

## Restore, create, migrate, and seed

From the repository root in PowerShell:

```powershell
dotnet restore
dotnet tool restore
dotnet ef migrations list
dotnet ef database update
```

When the SQL Server login has permission, `database update` creates the database and applies the store, Identity, and customer communication migrations. EF Core records each migration in `__EFMigrationsHistory`. The catalog seed contains 2 categories, 5 scent groups, 5 products, and 7 variants. The order tables start empty.

Generate a reviewable, idempotent SQL deployment script with:

```powershell
dotnet ef migrations script --idempotent --output .\db-v1.sql
```

New model changes should be captured by a new migration, not by editing a migration already applied to a shared database:

```powershell
dotnet ef migrations add <DescriptiveMigrationName>
dotnet ef migrations has-pending-model-changes
```

## Run the application

```powershell
dotnet run
```

The storefront catalog, Customer COD checkout, and Admin product/order screens use SQL Server by default. Set `Database:UseCustomerCatalog`, `Database:UseCustomerCheckout`, or `Database:UseAdminOrders` to `false` to restore the corresponding demo path. The Customer cart is stored in localStorage and checked against SQL Server when opening the cart or checkout. Apply migrations before starting the app.

The storefront follow-up uses the same catalog for the homepage carousel and the product pages. The Admin dashboard aggregates SQL orders and completed COD amounts. Its monthly chart groups by the order date in Vietnam time.

`dotnet ef database update` also applies `AddCustomerCommunications` to add `ContactMessages` and `NewsletterSubscriptions`. Contact requests are keyed by request ID and subscribers by normalized email. The Liên hệ and newsletter forms accept submissions in Development and Production, with antiforgery validation, separate rate limits and support for standard HTML form submission. The existing Admin access settings govern the inbox at `/Admin/Support`.

For an existing DB v1 database, `dotnet ef database update` applies `AddProductVariantRowVersion` and preserves existing product, variant, and order rows. A concurrent checkout or cancellation changes the variant version. An Admin edit submitted with an old version receives HTTP 409 and can reload the latest values.

Customer Identity routes, role/policy and user-id contract, and the `20261212111806_CustomerIdentity` migration are documented in [ISSUE_8_CUSTOMER_AUTH.md](ISSUE_8_CUSTOMER_AUTH.md). `dotnet ef database update` adds the Identity tables to either a new database or an existing DB v1 database; it preserves catalog and order rows and creates a unique index on normalized email.

Admin provisioning, the `Admin` role and `LumiAdminAccess` policy, environment behavior, routes, and issue #10 verification are documented in [ISSUE_10_ADMIN_AUTH.md](ISSUE_10_ADMIN_AUTH.md). Admin uses the Identity application cookie and has no standalone demo credentials.

## Acceptance scenarios

Run these against a disposable SQL Server database after applying the migration. They are scenarios to execute, not claims of completed tests.

| Scenario | Expected result |
| --- | --- |
| Create a product with a variant | Product and at least one variant commit together. Missing category/scent group, duplicate SKU/name, negative price or stock fail. |
| Submit a COD order with multiple variants | One pending order, item snapshots from DB, subtotal equal to line totals, fee/total `NULL`, and stock reduced by each requested quantity. |
| One line lacks stock | No order, item, history, or stock deduction remains. |
| Two concurrent requests contend for final stock | At most the request(s) with available stock commit; stock never becomes negative. |
| Replay same request ID and same content | Return the existing order; stock changes only once. |
| Replay same request ID with different content | Reject as a request conflict; do not alter stock. |
| Confirm with zero shipping fee | Pending becomes processing; fee is stored as zero, total equals subtotal, and both values remain fixed. |
| Confirm with a positive fee | Total equals subtotal plus fee; history records pending → processing. |
| Progress order | Only processing → shipping → completed succeeds; each accepted change records history. |
| Cancel pending or processing order | Status and history change atomically; each variant quantity is restored once. A pre-confirmation cancellation keeps fee/total `NULL`. |
| Cancel twice, cancel while shipping, or reopen a final order | Reject; no second stock restoration or status-history transition. |
| Change product/variant name, SKU, or price after ordering | Existing order lines retain their snapshots. Inactive product/variant remains queryable through existing order references. |

## Actual verification in this environment

- Final `dotnet restore`: passed. `dotnet build --no-restore`: passed with 0 warnings and 0 errors. `dotnet list package --vulnerable --include-transitive`: no vulnerable packages. An initial transitive `System.Security.Cryptography.Pkcs` 9.0.4 advisory was resolved by pinning 9.0.21.
- EF CLI `migrations add InitialDatabaseV1`: passed.
- `dotnet ef migrations script --idempotent`: passed and generated SQL for all seven tables and catalog seed.
- `dotnet ef migrations has-pending-model-changes`: passed; no pending model changes. Idempotent SQL generation passed again after the package update.
- SQL Server discovery found the default `MSSQLSERVER` service running and the configured `MSSQLLocalDB` instance installed. The LocalDB instance was initially stopped. Before migration, read-only checks confirmed both `LumiCandleDb` (the configured target) and a separate smoke database name were absent.
- The first `dotnet ef database update` attempt inside the sandbox failed with LocalDB automatic-instance error 50. The same command then succeeded with approved elevated execution and created `LumiCandleDb` from empty state; migration `20261210011419_InitialDatabaseV1` was applied. No existing database was deleted or overwritten.
- Direct `sqlcmd` verification found all seven requested tables, the EF migration history entry, all six foreign keys, the configured PK/unique/lookup indexes, and seed counts of 2 categories, 5 scent groups, 5 products, and 7 variants. Each seeded product has at least one variant. Order-related table counts were zero.
- The app started with `dotnet run --no-build --no-launch-profile --urls http://127.0.0.1:5087`; GET `/` returned HTTP 200. In this sandboxed launch, Data Protection logged DPAPI/key-directory access errors and HTTPS redirection could not infer an HTTPS port. A temporary process-only EventLog logging override allowed the HTTP smoke request; no app config or key files were changed.

## LocalDB business-logic E2E results

The scenarios below were executed against a new, isolated database named `LumiCandleDbV1E2E_20261210`, after confirming it did not exist. The existing `LumiCandleDb` was not used for writes. The reusable runner is `tests/DatabaseV1.E2E/DatabaseV1.E2E.csproj`; it calls the real `CatalogService`/`OrderService` with SQL Server-backed contexts, including separate contexts for the concurrent requests.

Run against another isolated DB by setting `ConnectionStrings__DefaultConnection` to its LocalDB connection, applying the migration, then running the console runner:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=LumiCandleDbV1E2E_20261210;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
dotnet ef database update
dotnet run --no-restore --project .\tests\DatabaseV1.E2E\DatabaseV1.E2E.csproj
```

| Scenario | Actual result |
| --- | --- |
| Multi-item checkout from seeded variants 1×2, 3×1, 6×2; verify order/items/initial history, snapshots, subtotal, exact stock reductions, and fee/total NULL before confirmation | **PASS** |
| Replay same `CheckoutRequestId` and content returns same order without second deduction; changed recipient under same key is rejected without stock change | **PASS** |
| Insufficient stock on a later line rolls back an earlier line reservation and creates no order/request key | **PASS** |
| Two independent contexts concurrently request 4 units each from isolated test stock of 5; exactly one order commits, one is rejected, and final stock is 1 | **PASS** |
| Confirm concurrency winner with 15,000 VND fee; total formula is correct and a second confirmation with a different fee is rejected without changing totals | **PASS** |
| Confirm multi-item order with zero fee, then cancel from processing; total is retained, all variants return to initial stock once, duplicate cancellation is rejected without extra history | **PASS** |
| Cancel a pending order; fee/total remain NULL, stock returns once, repeated cancellation is rejected | **PASS** |

Runner summary: **6 passed, 0 failed**. Read-only post-run inspection found 3 orders (2 cancelled, 1 processing), 5 order items, and 7 histories in the isolated E2E DB. The test-only concurrency product remains there with stock 1 so the run is inspectable. The existing `LumiCandleDb` remained at 2 categories, 5 scent groups, 5 products, 7 variants, 0 orders/items/histories; checked seed stocks for variants 1, 3, 6, and 7 remained 20, 20, 18, and 8.

These are service/database integration tests, not browser checkout/API-flow tests. The transition path through `shipping` to `completed`, simultaneous duplicate request-ID submissions, and editing a product after checkout were not executed in this run. The dedicated E2E database is intentionally left in place; no database was deleted.

## Customer/Admin MVC integration results

The MVC HTTP integration test project is `tests/DatabaseV1.WebIntegration/`. It runs the app in the ASP.NET Core TestServer against the isolated LocalDB connection, not the original `LumiCandleDb`.

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=LumiCandleDbV1E2E_20261210;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
dotnet test .\tests\DatabaseV1.WebIntegration\DatabaseV1.WebIntegration.csproj
```

**Actual result: 1 passed, 0 failed.** The test confirmed DB-backed product listing/detail HTML including variant ID, price and stock; submitted checkout with antiforgery and verified the DB-backed order result; read the same order in Admin list/detail; confirmed its fee and COD total; cancelled it and checked stock restoration/history; and verified static/sessionStorage demo selection remains available when the feature switches are off. Six service-level business test groups were also rerun: **6 passed, 0 failed**. `node --check` passed for modified Customer/Admin JavaScript.

## PR #6 follow-up regression checks

Set `ConnectionStrings__DefaultConnection` to a disposable SQL Server database and apply all migrations before running the service and HTTP suites:

```powershell
dotnet ef database update
dotnet run --project tests/DatabaseV1.E2E/DatabaseV1.E2E.csproj
dotnet test tests/DatabaseV1.WebIntegration/DatabaseV1.WebIntegration.csproj
node --test tests/DatabaseV1.Browser/cart-catalog.test.mjs
```

The service suite includes concurrent identical checkout submissions for the last unit. The HTTP suite covers Admin product writes, a stale variant edit, changed prices, stop selling, and restocking while preserving the order snapshot. The JavaScript suite covers legacy mapping, duplicate lines, availability, and preserving the original request after a lost response.

The follow-up passed 7 SQL-backed service scenarios, 2 MVC HTTP integration tests, and 4 JavaScript tests. A separate Chrome run against the same disposable LocalDB verified legacy cart recovery, variant replacement and COD, stale Admin inventory edits, and replay after a lost response with zero stock.

## Storefront SQL follow-up checks

The existing MVC HTTP suite also checks repeated contact submissions and newsletter deduplication across app hosts, production access rules, dashboard totals at Vietnam month boundaries, and featured product price and sale status changes.

After integrating Customer Identity, an isolated DB v1 database upgraded successfully and retained 7 products, 9 variants, and 4 test orders. The SQL service suite passed 7 scenarios on the migrated database. The HTTP integration suite passed 8 tests on each of a fresh database and the upgraded DB v1 database. All 4 cart JavaScript tests passed. A Chrome run on a separate LocalDB checked both communication forms and Admin Support, guest COD from the homepage and stock restoration, homepage prices after an Admin edit, and the carousel with one or zero products on sale.
