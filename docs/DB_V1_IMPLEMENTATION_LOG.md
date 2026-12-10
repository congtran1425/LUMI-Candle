# DB v1 implementation log

## Scope

Implement the seven Issue #3 tables with SQL Server and EF Core: `Categories`, `ScentGroups`, `Products`, `ProductVariants`, `Orders`, `OrderItems`, and `OrderStatusHistories`. This work includes Customer catalog/checkout and Admin order integration, with the legacy demo paths retained behind configuration switches.

## Sources reviewed

- GitHub Issue #3, including its acceptance criteria and owner comment. The issue defines the seven-table ERD and data dictionary, COD lifecycle, idempotency, stock handling, snapshots, and expected test cases.
- Repository source: `Program.cs`, `LUMI Candle.csproj`, `appsettings*.json`, `Models/CustomerProduct.cs`, customer storage/checkout JavaScript, admin demo JavaScript, controllers, and views.
- No repository ERD, data dictionary, or `docs` folder existed before this change.
- The referenced Google Docs document could not be opened by the available document connector or browser. Its DATABASE section has not been independently verified. Documentation here distinguishes repository/Issue #3 facts from that inaccessible source.

## Existing architecture found

- ASP.NET Core MVC targets .NET 10. `Program.cs` previously registered MVC and cookie authentication only; there was no centralized context, EF provider, or migrations.
- Customer product pages read the static `CustomerCatalog.Products` definitions in `Models/CustomerProduct.cs`.
- `wwwroot/js/customer/storage.js` stores cart and test orders in localStorage; `checkout.js` calls that browser-only persistence.
- `wwwroot/js/admin/demo.js` supplies admin product and order samples in sessionStorage. Admin controllers currently return views without database-backed query handlers.
- Existing Admin order JavaScript rendered from sessionStorage, allowed arbitrary status selection, and never called a server endpoint. Admin product management and dashboard also use the demo store.
- No existing ERD/data dictionary documents or database code were found in the repository.

## Design and implementation decisions

- Added one EF Core 10 SQL Server `ApplicationDbContext` and exactly the seven agreed tables. No extra database tables were added; EF's standard `__EFMigrationsHistory` is managed by the migrations system.
- Decimal VND columns use `decimal(18,0)`. UTC timestamps use `datetime2`; created timestamps default to `SYSUTCDATETIME()` where defined by the data model.
- Added unique indexes for category/scent group names, product SKU, product + variant name, order code, and checkout request ID. Added foreign keys, checks for valid statuses, COD payment, non-negative price/stock/fees/subtotal, positive quantity, matching line totals, and paired fee/total nullability.
- Product/catalog foreign keys and variant history references use restrictive deletes. Order items and status history cascade only when their order is deleted.
- `CatalogService.CreateProductAsync` creates a product and one or more variants in one transaction, enforcing the minimum-one-variant rule for application writes.
- `OrderService` reads price and product data on the server, creates item snapshots, aggregates repeated variant lines, conditionally decrements stock, records the initial status, and saves the order in one transaction. A unique request ID plus replay content comparison prevents duplicate deductions and rejects reuse with different content.
- Stock is deducted atomically when the customer places the order, as specified explicitly by Issue #3. Admin confirmation changes pending to processing and locks the shipping fee and COD total. This resolves the brief's shorthand “inventory deduction when an order is confirmed” in favor of the detailed Issue #3 flow.
- Status transitions use compare-and-set updates inside transactions. Cancellation is allowed only from pending/processing and restores each line's stock in the same transaction as status/history; a concurrent cancellation can only win once.
- The default development connection uses Windows LocalDB and has no password. Override `ConnectionStrings__DefaultConnection` for other environments; do not commit credentials.
- Database services are registered in the application composition root. The verified Customer catalog/checkout and Admin order views now use SQL Server by default, while the legacy demo paths remain available through feature switches.
- Added `CustomerCatalogService` and mapped its DB results into the existing customer view model. Customer product and detail pages show active database product/variant rows, DB prices, stock, and variant IDs. `Database:UseCustomerCatalog=false` restores the static catalog.
- Customer checkout posts request ID, recipient, variant IDs, and quantities to `HomeController`; the controller delegates order creation to the existing `OrderService`. Price/stock are never accepted from the browser as authoritative. Antiforgery validation protects the POST. The browser cart remains in localStorage, and clears only after a successful DB response; the demo localStorage order path remains available when `Database:UseCustomerCheckout=false`.
- Added `AdminOrderQueryService` for DB-backed order list/detail DTOs. `AdminController` endpoints read orders and delegate confirm/cancel/transitions to the same `OrderService` used by Customer checkout. The database order UI consumes server-provided allowed transitions and the shipping fee field is shown for confirmation. Existing demo `orders.js` remains the fallback when `Database:UseAdminOrders=false`.
- The default appsettings now enables the three verified DB flows. Admin product CRUD and dashboard analytics still use the existing sessionStorage demo, and the Admin controller remains development-only as in the original project.

## Files created or changed

- Added database entities under `Models/Database/` and `Data/ApplicationDbContext.cs`.
- Added `Services/OrderService.cs` and `Services/CatalogService.cs`.
- Added `Services/CustomerCatalogService.cs`, `Services/AdminOrderQueryService.cs`, and `Services/CustomerCheckoutModels.cs`.
- Added `wwwroot/js/admin/orders-database.js`; updated Customer catalog/detail/checkout and storage modules plus their existing views/controllers.
- Added `tests/DatabaseV1.WebIntegration/` for MVC HTTP integration and retained `tests/DatabaseV1.E2E/` for the direct SQL-backed service scenarios.
- Added `Migrations/20261210011419_InitialDatabaseV1.cs`, its designer, and `ApplicationDbContextModelSnapshot.cs`.
- Added `.config/dotnet-tools.json` to pin the EF CLI to 10.0.0.
- Added EF package references, SQL Server registration, a patched `System.Security.Cryptography.Pkcs` 9.0.21 dependency override, and a local development connection string in the project configuration.
- Added `docs/DB_V1_SETUP_AND_TESTING.md` and `docs/DATABASE_V1_GOOGLE_DOCS.md`.
- This log is maintained in `docs/DB_V1_IMPLEMENTATION_LOG.md`.

## Verification and errors

- Initial `dotnet restore`/build succeeded but reported NU1902/NU1903 for transitive `System.Security.Cryptography.Pkcs` 9.0.4. Dependency inspection traced it to the EF Design toolchain; the project now pins the patched compatible 9.0.21 package.
- Final `dotnet restore`: succeeded. `dotnet build --no-restore`: succeeded with 0 warnings and 0 errors. `dotnet list package --vulnerable --include-transitive`: reported no vulnerable packages.
- `dotnet ef migrations add InitialDatabaseV1`: succeeded.
- `dotnet ef migrations script --idempotent`: succeeded and generated SQL for the seven tables and seeded catalog.
- `dotnet ef migrations has-pending-model-changes`: reported no changes since the generated migration. An idempotent SQL script was regenerated after the dependency update.
- Local SQL discovery: SQL Server default service `MSSQLSERVER` was running; `sqllocaldb.exe` and `sqlcmd.exe` were installed. Configured `(localdb)\MSSQLLocalDB` instance was present (initially stopped). The configured database `LumiCandleDb` and isolated smoke database were both confirmed absent before migration. No credentials were needed or displayed.
- The first `dotnet ef database update` attempt inside the sandbox failed with LocalDB automatic-instance error 50. Re-running with approved elevated execution succeeded: EF created the previously absent `LumiCandleDb` and applied `20261210011419_InitialDatabaseV1`. No existing database was deleted or modified.
- Direct SQL Server metadata verification found all seven requested tables and the migration history entry. It found six foreign keys: products → categories/scent groups, variants → products, order items → orders/variants, and histories → orders, with the configured cascade/restrict actions. Primary/unique indexes and lookup indexes were present, including unique category/scent names, product SKU, product/variant name, order code/request ID, and the documented order lookup indexes.
- Seed verification returned 2 categories, 5 scent groups, 5 products, and 7 variants; all five seeded products had at least one variant. Orders, order items, and status histories were empty as expected.
- First metadata query attempt had a SQL collation conflict in a combined `UNION`; it was rewritten as independent metadata queries and completed successfully. This was a verification-query issue, not a migration/database error.
- App smoke test: `dotnet run --no-build --no-launch-profile --urls http://127.0.0.1:5087` started successfully, and a GET to `/` returned HTTP 200. The sandboxed process logged Data Protection DPAPI/key-directory access errors and an HTTPS-port discovery warning; these did not prevent the HTTP smoke request. A first request attempt in the sandbox failed due EventLog logging access, so the successful run disabled the EventLog provider for that temporary process only. No application configuration or key files were changed.
- Customer/Admin MVC integration test: `dotnet test tests/DatabaseV1.WebIntegration/DatabaseV1.WebIntegration.csproj --no-restore` passed (1 passed, 0 failed) against the isolated LocalDB E2E database. It exercised DB-backed catalog/detail HTML, checkout POST with antiforgery, Admin order list/detail, fee confirmation, cancellation, stock restoration, and the feature-flagged Customer/Admin demo fallback.
- The six SQL-backed business-logic test groups were rerun after app integration and passed (6 passed, 0 failed). JavaScript syntax checks for the changed customer/admin modules passed with `node --check`.
- Initial local EF tool restore was blocked from writing to the user NuGet cache by the sandbox; it was rerun with approved elevated execution and succeeded. No secrets were output or added.

## Initial implementation status

- Implemented: seven entities, mappings/constraints/indexes, catalog seed, DI, migration, catalog creation service, COD order service, transaction/concurrency/idempotency/status/snapshot logic, and setup/academic transfer documentation.
- Still untested: processing → shipping → completed progression; simultaneously submitted duplicate request IDs; simultaneous cancellation race; and snapshot persistence after later product edits. The isolated test database remains for inspection and was not deleted.
- Integration limitation: Customer cart state remains in localStorage by design. Admin product CRUD and dashboard summaries remain sessionStorage-driven; the requested order flow and Customer purchase flows use SQL Server.
- Documentation limitation: the Google Docs DATABASE section could not be accessed, so no claims of alignment to that section are made beyond Issue #3 and repository evidence.

## PR #6 follow-up

- Checkout takes a transaction-owned lock per request ID before checking existing orders or reserving stock.
- The Admin product form and catalog use SQL Server. A version on each variant prevents stale changes after a checkout or cancellation.
- The browser cart resolves older lines against active SQL variants. Customers can correct individual lines and review the current prices before checkout.
- The setup guide records the follow-up regression checks.
