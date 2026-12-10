# LUMI Candle — Database V1

## 1. Introduction and implementation objectives

Database V1 establishes a shared relational foundation for the customer and administrator sides of LUMI Candle. It uses SQL Server and Entity Framework Core migrations. The implementation covers the seven tables agreed in GitHub Issue #3, catalog sample data, and application services for catalog creation and COD order lifecycle rules.

This Markdown is prepared for transfer into the existing Google Docs tab named “DATABASE V1.” The referenced project Google Doc could not be accessed through the available connected document session or browser in this work session. The schema and requirements below are grounded in Issue #3 and the checked-in repository; the inaccessible DATABASE section has not been treated as verified.

## 2. Existing system assessment

The repository is an ASP.NET Core MVC application targeting .NET 10. Before Database V1, the project had no EF Core provider, shared `DbContext`, migration, or ORM-based data access.

- Customer product/category display data is defined statically by `CustomerCatalog` and `CustomerProduct` in `Models/CustomerProduct.cs`.
- The customer cart and test-order records are kept in browser localStorage through `wwwroot/js/customer/storage.js`; checkout uses that local persistence.
- Admin demo products and orders are provided by `wwwroot/js/admin/demo.js` and stored in sessionStorage.
- Admin MVC actions return views; the current admin order experience is not backed by database records.

The existing frontend demo flows are retained behind configuration switches. Customer catalog, detail, COD checkout, and Admin order list/detail/confirmation/cancellation use SQL Server by default. The browser cart remains in localStorage; Admin product management and dashboard remain sessionStorage demos.

## 3. Database scope

Database V1 contains exactly these application tables:

1. `Categories`
2. `ScentGroups`
3. `Products`
4. `ProductVariants`
5. `Orders`
6. `OrderItems`
7. `OrderStatusHistories`

Checkout is guest-capable and COD-only. Customer accounts and a server-side cart are outside this version. Money is VND in whole units (`decimal(18,0)`); timestamps are UTC (`datetime2`).

## 4. ERD and relationships

```mermaid
erDiagram
    Categories ||--o{ Products : categorizes
    ScentGroups ||--o{ Products : classifies
    Products ||--|{ ProductVariants : has
    Orders ||--|{ OrderItems : contains
    ProductVariants ||--o{ OrderItems : ordered_as
    Orders ||--|{ OrderStatusHistories : records
```

Each product has one required category and one required scent group. A product is created with at least one variant by `CatalogService` in one transaction. Each order has one or more item snapshots and an initial status-history record. Historical order items retain their variant foreign key, and catalog/product-variant deletion is restricted so historical references remain available.

## 5. Data dictionary

`PK` means primary key, `FK` foreign key, `UQ` unique constraint/index, and `NULL` means optional. `CreatedAt`/`ChangedAt`/`OrderDate` values are UTC by application convention. SQL types below reflect the EF SQL Server migration.

### 5.1 Categories

| Column | SQL type | Null | Key / rule | Meaning |
| --- | --- | --- | --- | --- |
| `CategoryId` | `int IDENTITY` | No | PK | Category identifier. |
| `Name` | `nvarchar(100)` | No | UQ | Category name. |
| `Description` | `nvarchar(500)` | Yes | — | Description. |
| `IsActive` | `bit` | No | Default `1` | Category active flag. |
| `CreatedAt` | `datetime2` | No | Default `SYSUTCDATETIME()` | UTC creation time. |

### 5.2 ScentGroups

| Column | SQL type | Null | Key / rule | Meaning |
| --- | --- | --- | --- | --- |
| `ScentGroupId` | `int IDENTITY` | No | PK | Scent group identifier. |
| `Name` | `nvarchar(100)` | No | UQ | Scent group name. |
| `Description` | `nvarchar(500)` | Yes | — | Description. |
| `IsActive` | `bit` | No | Default `1` | Active flag. |
| `CreatedAt` | `datetime2` | No | Default `SYSUTCDATETIME()` | UTC creation time. |

### 5.3 Products

| Column | SQL type | Null | Key / rule | Meaning |
| --- | --- | --- | --- | --- |
| `ProductId` | `int IDENTITY` | No | PK | Product identifier. |
| `CategoryId` | `int` | No | FK → `Categories.CategoryId` | Required category. |
| `ScentGroupId` | `int` | No | FK → `ScentGroups.ScentGroupId` | Required scent group. |
| `SKU` | `nvarchar(50)` | No | UQ | Product SKU. |
| `Name` | `nvarchar(150)` | No | — | Product name. |
| `Description` | `nvarchar(max)` | Yes | — | Product description. |
| `TopNotes` | `nvarchar(200)` | Yes | — | Top fragrance notes. |
| `HeartNotes` | `nvarchar(200)` | Yes | — | Heart fragrance notes. |
| `BaseNotes` | `nvarchar(200)` | Yes | — | Base fragrance notes. |
| `ImagePath` | `nvarchar(512)` | Yes | — | Image path. |
| `IsActive` | `bit` | No | Default `1` | `0` means no longer for sale; record is retained. |
| `CreatedAt` | `datetime2` | No | Default `SYSUTCDATETIME()` | UTC creation time. |
| `UpdatedAt` | `datetime2` | Yes | — | UTC update time. |

### 5.4 ProductVariants

| Column | SQL type | Null | Key / rule | Meaning |
| --- | --- | --- | --- | --- |
| `VariantId` | `int IDENTITY` | No | PK | Variant identifier. |
| `ProductId` | `int` | No | FK → `Products.ProductId` | Parent product. |
| `Name` | `nvarchar(100)` | No | UQ with `ProductId` | Variant label. |
| `Price` | `decimal(18,0)` | No | `>= 0` | Current VND price. |
| `Stock` | `int` | No | `>= 0` | Available stock. |
| `IsActive` | `bit` | No | Default `1` | Sale availability. |
| `CreatedAt` | `datetime2` | No | Default `SYSUTCDATETIME()` | UTC creation time. |
| `UpdatedAt` | `datetime2` | Yes | — | UTC update time. |
| `RowVersion` | `rowversion` | No | Generated by SQL Server | Changes when the variant changes, including stock adjustments. |

### 5.5 Orders

| Column | SQL type | Null | Key / rule | Meaning |
| --- | --- | --- | --- | --- |
| `OrderId` | `int IDENTITY` | No | PK | Order identifier. |
| `OrderCode` | `nvarchar(50)` | No | UQ | Display order code. |
| `CheckoutRequestId` | `uniqueidentifier` | No | UQ | Idempotency key for one checkout submission. |
| `RecipientName` | `nvarchar(150)` | No | — | Recipient snapshot. |
| `Phone` | `nvarchar(20)` | No | — | Recipient phone snapshot. |
| `ShippingAddress` | `nvarchar(500)` | No | — | Address snapshot. |
| `OrderDate` | `datetime2` | No | — | UTC order time. |
| `PaymentMethod` | `varchar(10)` | No | Check: `COD` | V1 payment method. |
| `Status` | `varchar(16)` | No | Check: allowed status values; default `pending` | Current order state. |
| `Subtotal` | `decimal(18,0)` | No | `>= 0` | Sum of line totals. |
| `ShippingFee` | `decimal(18,0)` | Yes | Paired with `TotalAmount`; non-negative once set | NULL before confirmation; zero means confirmed free shipping. |
| `TotalAmount` | `decimal(18,0)` | Yes | Paired with `ShippingFee`; equals subtotal + fee | NULL before confirmation; COD amount after confirmation. |
| `Note` | `nvarchar(500)` | Yes | — | Order note. |

Valid status values are `pending`, `processing`, `shipping`, `completed`, and `cancelled`.

### 5.6 OrderItems

| Column | SQL type | Null | Key / rule | Meaning |
| --- | --- | --- | --- | --- |
| `OrderItemId` | `int IDENTITY` | No | PK | Line identifier. |
| `OrderId` | `int` | No | FK → `Orders.OrderId` | Parent order. |
| `VariantId` | `int` | No | FK → `ProductVariants.VariantId` | Referenced variant. |
| `ProductNameSnapshot` | `nvarchar(150)` | No | — | Product name at checkout. |
| `ProductSKUSnapshot` | `nvarchar(50)` | No | — | Product SKU at checkout. |
| `VariantNameSnapshot` | `nvarchar(100)` | No | — | Variant name at checkout. |
| `UnitPrice` | `decimal(18,0)` | No | `>= 0` | DB price at checkout. |
| `Quantity` | `int` | No | `> 0` | Quantity ordered. |
| `LineTotal` | `decimal(18,0)` | No | `UnitPrice × Quantity` | Line amount. |

An order/variant pair is unique; repeated incoming lines are combined by the checkout service.

### 5.7 OrderStatusHistories

| Column | SQL type | Null | Key / rule | Meaning |
| --- | --- | --- | --- | --- |
| `HistoryId` | `int IDENTITY` | No | PK | History identifier. |
| `OrderId` | `int` | No | FK → `Orders.OrderId` | Parent order. |
| `OldStatus` | `varchar(16)` | Yes | NULL for initial history | Previous status. |
| `NewStatus` | `varchar(16)` | No | Check: allowed status values | Resulting status. |
| `ChangedAt` | `datetime2` | No | — | UTC transition time. |
| `Note` | `nvarchar(500)` | Yes | — | Transition note. |

## 6. Entity and DbContext implementation

The entity classes live in `Models/Database/`; `Data/ApplicationDbContext.cs` maps each entity to the matching table and defines keys, relationships, SQL types, indexes, defaults, and checks. The migration snapshot is used by EF tooling to detect future model changes.

`CatalogService.CreateProductAsync` persists the product and its required variant collection in one transaction. `OrderService` provides:

- `CreateCodOrderAsync`: validates guest recipient/items, reads active variant/product price and snapshots from SQL Server, performs conditional stock deductions, writes the pending order/items/initial history, and commits atomically.
- Idempotent replay by unique `CheckoutRequestId`; matching content returns the prior order, while differing content raises a request conflict.
- `ConfirmAsync`: moves pending to processing and stores the shipping fee and calculated total together. A zero fee is a stored zero.
- `TransitionAsync`: allows processing → shipping → completed and cancellation only from pending/processing. Cancellation restores stock and writes history in the same transaction.

Database constraints provide a final guard against negative stock/prices, invalid status/payment values, duplicate keys, invalid quantities, and inconsistent order totals. Conditional SQL updates and transaction rollback handle concurrent stock claims and state transitions. Application-level service usage is required for the “at least one variant,” snapshots, idempotency comparison, allowed transition graph, and stock restoration rules.

## 7. SQL Server configuration

`Program.cs` registers SQL Server `ApplicationDbContext`, `ICatalogService`, and `IOrderService` with dependency injection. The default connection string is a password-free LocalDB development string in `appsettings.json`. Override `ConnectionStrings__DefaultConnection` for other environments. Keep production connection credentials outside source control in secret configuration.

## 8. EF Core migration process

The EF Core runtime/provider and design packages are pinned to `10.0.0`; `.config/dotnet-tools.json` pins the CLI. Initial migration is `20261210011419_InitialDatabaseV1`.

```powershell
dotnet restore
dotnet tool restore
dotnet ef migrations list
dotnet ef database update
dotnet ef migrations script --idempotent --output .\db-v1.sql
```

Create later migrations with `dotnet ef migrations add <Name>` and verify with `dotnet ef migrations has-pending-model-changes`. Migration application is an explicit deployment/setup command; the app does not migrate the database automatically at startup.

## 9. Business rules and transactions

- **Checkout:** SQL Server is the source of current price and stock. Checkout only accepts active variants on active products. It stores product name, SKU, variant name, unit price, quantity, and line total snapshots.
- **Atomic order:** all item reservations, order rows, initial status history, and stock deductions are in one transaction. A failed line rolls back the entire operation.
- **Concurrency:** stock decreases use conditional updates (`Stock >= requested quantity`) in SQL Server. Contending updates cannot both consume unavailable final stock. The unique checkout request key protects retries; the loser of a duplicate insert rolls back its stock changes before returning the committed order.
- **Status/confirmation:** `pending` is created on checkout. Confirmation is `pending → processing` and locks shipping fee and COD total (`Subtotal + ShippingFee`). Shipping fee and total remain unchanged afterwards.
- **Cancellation:** only `pending` or `processing` can cancel. Status compare-and-set, exact-once inventory restoration, and history insertion share a transaction. Pre-confirm cancellation retains NULL shipping fee and total; post-confirm cancellation retains the confirmed amounts.
- **History:** initial row has `OldStatus = NULL`, `NewStatus = pending`; each successful transition adds a matching row.

The issue's detailed checkout rule says stock is deducted when the customer places an order. That detailed rule is followed here; the separate brief phrase “when an order is confirmed” is interpreted as confirmation for shipping-fee/COD finalization, not the stock reservation time.

## 10. Testing methodology and actual results

The acceptance cases are documented in `DB_V1_SETUP_AND_TESTING.md`: empty-database migration/seed, FK and unique/check validation, multi-line COD, rollback on insufficient stock, concurrent last-stock claims, same/different-content retries, zero/positive shipping fee, status progression, cancellation/restoration, and historical snapshots.

Executed in this environment:

- Final restore and build succeeded; build reported 0 warnings and 0 errors. The transitive `System.Security.Cryptography.Pkcs` 9.0.4 advisory was resolved by pinning version 9.0.21; the NuGet vulnerability scan then reported no vulnerable packages.
- EF migration generation and idempotent SQL script generation succeeded, including a regeneration after the dependency update.
- `dotnet ef migrations has-pending-model-changes` found no pending changes.
- The first sandboxed `dotnet ef database update` attempt failed with LocalDB automatic-instance error 50. The command was rerun with approved elevated execution and successfully created `LumiCandleDb` from an absent state, then applied migration `20261210011419_InitialDatabaseV1`. Direct SQL inspection verified all seven tables, migration history, foreign keys/indexes, and seed counts (2 categories, 5 scent groups, 5 products, 7 variants). The existing database was not overwritten.
- The six SQL-backed business-logic groups passed against isolated `LumiCandleDbV1E2E_20261210` (6 passed, 0 failed). The MVC integration test against that isolated database passed (1 passed, 0 failed), covering DB-backed Customer catalog/detail, antiforgery-protected checkout, Admin order list/detail, fee confirmation, cancellation, stock restoration, and demo fallback switches.
- The final application build succeeded with 0 warnings and 0 errors. Changed Customer/Admin JavaScript passed `node --check`.

## 11. Implementation summary

Database V1 includes seven application tables, SQL Server constraints and seed data, atomic catalog creation, and transactional COD checkout. Customer catalog/checkout and Admin product/order flows use the shared database. The follow-up migration adds optimistic concurrency for variants. Checkout serializes retries by request ID before reading stock and reconciles browser carts against the active catalog. The setup guide lists the demo switches.

## 12. Remaining limitations and future improvements

- The Admin dashboard uses demo data. The customer cart persists in browser localStorage.
- The verification record in the setup guide covers checkout replay and editing a product after an order snapshot. The `shipping` to `completed` transition and simultaneous cancellation race were outside those runs.
- The Google Docs DATABASE section was inaccessible in this session and should be reconciled when access is available.
- Decide on production secret management, deployment migration process, monitoring, and operational backup/restore.
- Keep transitive package vulnerability scans part of routine dependency maintenance.
- Reconcile this document against the project Google Docs DATABASE section when access is available.
