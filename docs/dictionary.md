# Từ điển dữ liệu — LUMI Candle DB v1 (SQL Server)

Tài liệu mô tả schema được triển khai bởi `ApplicationDbContext` và migration `20261210011419_InitialDatabaseV1`. Các khóa chính kiểu `INT` được SQL Server sinh bằng `IDENTITY(1,1)`. Thời điểm nghiệp vụ do ứng dụng ghi dùng UTC; các cột có default thời gian là `CreatedAt` với `SYSUTCDATETIME()`.

## Quy ước

- `NOT NULL`/`NULL` nêu đúng khả năng null của migration.
- `UNIQUE` là unique index; các chỉ mục không unique cũng được nêu khi hữu ích.
- FK `RESTRICT` tương ứng `NO ACTION` trong SQL Server; `CASCADE` xóa các bản ghi con theo bản ghi cha.
- `IsActive` có default `1`. `CreatedAt` mặc định `SYSUTCDATETIME()` ở Categories, ScentGroups, Products, ProductVariants. Các cột `DATETIME2` không tự mang thông tin timezone; ứng dụng sử dụng UTC.

## 1. Categories

| Cột | Kiểu SQL Server | Null | Khóa / mặc định / mô tả |
|---|---|---|---|
| `CategoryId` | `INT IDENTITY(1,1)` | NOT NULL | PK |
| `Name` | `NVARCHAR(100)` | NOT NULL | UNIQUE (`IX_Categories_Name`) |
| `Description` | `NVARCHAR(500)` | NULL | Mô tả danh mục |
| `IsActive` | `BIT` | NOT NULL | DEFAULT `1` |
| `CreatedAt` | `DATETIME2` | NOT NULL | DEFAULT `SYSUTCDATETIME()`, UTC |

## 2. ScentGroups

| Cột | Kiểu SQL Server | Null | Khóa / mặc định / mô tả |
|---|---|---|---|
| `ScentGroupId` | `INT IDENTITY(1,1)` | NOT NULL | PK |
| `Name` | `NVARCHAR(100)` | NOT NULL | UNIQUE (`IX_ScentGroups_Name`) |
| `Description` | `NVARCHAR(500)` | NULL | Mô tả nhóm hương |
| `IsActive` | `BIT` | NOT NULL | DEFAULT `1` |
| `CreatedAt` | `DATETIME2` | NOT NULL | DEFAULT `SYSUTCDATETIME()`, UTC |

## 3. Products

| Cột | Kiểu SQL Server | Null | Khóa / mặc định / mô tả |
|---|---|---|---|
| `ProductId` | `INT IDENTITY(1,1)` | NOT NULL | PK |
| `CategoryId` | `INT` | NOT NULL | FK → `Categories.CategoryId`; DELETE RESTRICT/NO ACTION; index |
| `ScentGroupId` | `INT` | NOT NULL | FK → `ScentGroups.ScentGroupId`; DELETE RESTRICT/NO ACTION; index |
| `SKU` | `NVARCHAR(50)` | NOT NULL | UNIQUE (`IX_Products_SKU`) |
| `Name` | `NVARCHAR(150)` | NOT NULL | Tên sản phẩm |
| `Description` | `NVARCHAR(MAX)` | NULL | Mô tả |
| `TopNotes` | `NVARCHAR(200)` | NULL | Hương đầu |
| `HeartNotes` | `NVARCHAR(200)` | NULL | Hương giữa |
| `BaseNotes` | `NVARCHAR(200)` | NULL | Hương cuối |
| `ImagePath` | `NVARCHAR(512)` | NULL | Đường dẫn ảnh |
| `IsActive` | `BIT` | NOT NULL | DEFAULT `1` |
| `CreatedAt` | `DATETIME2` | NOT NULL | DEFAULT `SYSUTCDATETIME()`, UTC |
| `UpdatedAt` | `DATETIME2` | NULL | Thời điểm cập nhật, UTC theo quy ước ứng dụng |

Không có CHECK constraint ở cấp DB trên bảng này.

## 4. ProductVariants

| Cột | Kiểu SQL Server | Null | Khóa / mặc định / mô tả |
|---|---|---|---|
| `VariantId` | `INT IDENTITY(1,1)` | NOT NULL | PK |
| `ProductId` | `INT` | NOT NULL | FK → `Products.ProductId`; DELETE RESTRICT/NO ACTION; index thành phần |
| `Name` | `NVARCHAR(100)` | NOT NULL | Cùng `ProductId` tạo UNIQUE (`IX_ProductVariants_ProductId_Name`) |
| `Price` | `DECIMAL(18,0)` | NOT NULL | CHECK `CK_ProductVariants_Price_NonNegative`: `[Price] >= 0` |
| `Stock` | `INT` | NOT NULL | CHECK `CK_ProductVariants_Stock_NonNegative`: `[Stock] >= 0` |
| `IsActive` | `BIT` | NOT NULL | DEFAULT `1` |
| `CreatedAt` | `DATETIME2` | NOT NULL | DEFAULT `SYSUTCDATETIME()`, UTC |
| `UpdatedAt` | `DATETIME2` | NULL | UTC theo quy ước ứng dụng |
| `RowVersion` | `ROWVERSION` | NOT NULL | SQL Server tự tăng phiên bản khi dòng thay đổi. Admin dùng giá trị đã đọc để kiểm tra xung đột. |

## 5. Orders

| Cột | Kiểu SQL Server | Null | Khóa / mặc định / mô tả |
|---|---|---|---|
| `OrderId` | `INT IDENTITY(1,1)` | NOT NULL | PK |
| `OrderCode` | `NVARCHAR(50)` | NOT NULL | UNIQUE (`IX_Orders_OrderCode`) |
| `CheckoutRequestId` | `UNIQUEIDENTIFIER` | NOT NULL | UNIQUE (`IX_Orders_CheckoutRequestId`) |
| `RecipientName` | `NVARCHAR(150)` | NOT NULL | Người nhận |
| `Phone` | `NVARCHAR(20)` | NOT NULL | Điện thoại |
| `ShippingAddress` | `NVARCHAR(500)` | NOT NULL | Địa chỉ giao hàng |
| `OrderDate` | `DATETIME2` | NOT NULL | Ứng dụng ghi UTC |
| `PaymentMethod` | `VARCHAR(10)` | NOT NULL | DEFAULT `'COD'`; CHECK `CK_Orders_PaymentMethod_COD`: chỉ `'COD'` |
| `Status` | `VARCHAR(16)` | NOT NULL | DEFAULT `'pending'`; CHECK `CK_Orders_Status`: pending, processing, shipping, completed, cancelled |
| `Subtotal` | `DECIMAL(18,0)` | NOT NULL | CHECK `CK_Orders_Subtotal_NonNegative`: `>= 0` |
| `ShippingFee` | `DECIMAL(18,0)` | NULL | Để NULL trước xác nhận |
| `TotalAmount` | `DECIMAL(18,0)` | NULL | Để NULL trước xác nhận |
| `Note` | `NVARCHAR(500)` | NULL | Ghi chú |

CHECK `CK_Orders_FeeAndTotal_Together` yêu cầu `ShippingFee` và `TotalAmount` cùng NULL hoặc cùng NOT NULL. CHECK `CK_Orders_TotalAmount_Matches` yêu cầu khi có tổng thì phí giao hàng không âm và `TotalAmount = Subtotal + ShippingFee`. Có index `IX_Orders_Status_OrderDate` (không unique).

## 6. OrderItems

| Cột | Kiểu SQL Server | Null | Khóa / mặc định / mô tả |
|---|---|---|---|
| `OrderItemId` | `INT IDENTITY(1,1)` | NOT NULL | PK |
| `OrderId` | `INT` | NOT NULL | FK → `Orders.OrderId`; DELETE CASCADE |
| `VariantId` | `INT` | NOT NULL | FK → `ProductVariants.VariantId`; DELETE RESTRICT/NO ACTION |
| `ProductNameSnapshot` | `NVARCHAR(150)` | NOT NULL | Tên sản phẩm tại thời điểm đặt |
| `ProductSKUSnapshot` | `NVARCHAR(50)` | NOT NULL | SKU tại thời điểm đặt |
| `VariantNameSnapshot` | `NVARCHAR(100)` | NOT NULL | Tên biến thể tại thời điểm đặt |
| `UnitPrice` | `DECIMAL(18,0)` | NOT NULL | CHECK `CK_OrderItems_UnitPrice_NonNegative`: `>= 0` |
| `Quantity` | `INT` | NOT NULL | CHECK `CK_OrderItems_Quantity_Positive`: `> 0` |
| `LineTotal` | `DECIMAL(18,0)` | NOT NULL | CHECK `CK_OrderItems_LineTotal_Matches`: `LineTotal = UnitPrice * Quantity` |

Có UNIQUE (`OrderId`, `VariantId`) (`IX_OrderItems_OrderId_VariantId`) và index không unique trên `VariantId` (`IX_OrderItems_VariantId`).

## 7. OrderStatusHistories

| Cột | Kiểu SQL Server | Null | Khóa / mặc định / mô tả |
|---|---|---|---|
| `HistoryId` | `INT IDENTITY(1,1)` | NOT NULL | PK |
| `OrderId` | `INT` | NOT NULL | FK → `Orders.OrderId`; DELETE CASCADE |
| `OldStatus` | `VARCHAR(16)` | NULL | NULL ở bản ghi trạng thái đầu tiên |
| `NewStatus` | `VARCHAR(16)` | NOT NULL | CHECK `CK_OrderStatusHistories_NewStatus`: thuộc tập trạng thái hợp lệ |
| `ChangedAt` | `DATETIME2` | NOT NULL | UTC theo quy ước ứng dụng |
| `Note` | `NVARCHAR(500)` | NULL | Ghi chú thay đổi |

Index không unique `IX_OrderStatusHistories_OrderId_ChangedAt` trên (`OrderId`, `ChangedAt`).

## Bảng quan hệ và bội số

| Bảng cha | Bảng con | Bội số | Khóa ngoại và xóa |
|---|---|---|---|
| `Categories` | `Products` | Categories (1) — (0..N) Products | `Products.CategoryId`, RESTRICT/NO ACTION |
| `ScentGroups` | `Products` | ScentGroups (1) — (0..N) Products | `Products.ScentGroupId`, RESTRICT/NO ACTION |
| `Products` | `ProductVariants` | Products (1) — (1..N) ProductVariants theo nghiệp vụ tạo sản phẩm | `ProductVariants.ProductId`, RESTRICT/NO ACTION |
| `Orders` | `OrderItems` | Orders (1) — (1..N) OrderItems theo luồng checkout | `OrderItems.OrderId`, CASCADE |
| `ProductVariants` | `OrderItems` | ProductVariants (1) — (0..N) OrderItems | `OrderItems.VariantId`, RESTRICT/NO ACTION |
| `Orders` | `OrderStatusHistories` | Orders (1) — (1..N) OrderStatusHistories theo luồng tạo đơn | `OrderStatusHistories.OrderId`, CASCADE |

`1..N` ở ProductVariants và OrderItems là ràng buộc nghiệp vụ/service, không có CHECK hay constraint quan hệ tối thiểu tương ứng trong SQL Server.

## Ràng buộc nghiệp vụ của Issue #3

- Tạo sản phẩm qua `CatalogService` phải kèm ít nhất một biến thể. Mỗi biến thể có giá VND nguyên không âm, tồn kho không âm; tên biến thể không trùng nhau trong cùng sản phẩm (unique index DB theo `(ProductId, Name)`).
- Ngừng bán bằng cách đặt `IsActive = 0` trên sản phẩm hoặc biến thể; không xóa dữ liệu catalog trong luồng này.
- `CheckoutRequestId` là GUID duy nhất cho lần checkout. Gửi lại cùng ID và cùng nội dung trả về đơn đã tạo; dùng lại ID với nội dung khác phát sinh conflict. UNIQUE index DB là lớp bảo vệ idempotency.
- Trạng thái đơn đi theo luồng `pending → processing → shipping → completed`; có thể hủy từ `pending` hoặc `processing` sang `cancelled`. Các chuyển tiếp khác bị từ chối bởi service. CHECK DB giới hạn tập status nhưng không áp đặt chuyển tiếp giữa các status.
- Khi xác nhận đơn `pending`, service chốt `ShippingFee` và `TotalAmount = Subtotal + ShippingFee`, đồng thời chuyển sang `processing`. Trước xác nhận cả hai giá trị là NULL; CHECK DB buộc chúng cùng null/cùng có giá trị và đảm bảo phép cộng.
- Tạo checkout trừ tồn kho. Khi hủy hợp lệ, service cộng lại tồn kho các dòng hàng trong cùng transaction; do trạng thái chỉ chuyển sang `cancelled` một lần và không có chuyển tiếp ra khỏi `cancelled`, thao tác hoàn tồn chỉ xảy ra một lần qua luồng nghiệp vụ.
- Khi tạo đơn, service ghi lịch sử đầu tiên với `OldStatus = NULL`, `NewStatus = 'pending'`. Những thay đổi sau ghi `OldStatus`, `NewStatus`, thời điểm và ghi chú.

## ERD (Mermaid)

```mermaid
erDiagram
    Categories ||--o{ Products : categorizes
    ScentGroups ||--o{ Products : classifies
    Products ||--|{ ProductVariants : has
    Orders ||--|{ OrderItems : contains
    ProductVariants ||--o{ OrderItems : referenced_by
    Orders ||--|{ OrderStatusHistories : records

    Categories {
        int CategoryId PK
        nvarchar100 Name UK
        nvarchar500 Description
        bit IsActive
        datetime2 CreatedAt
    }
    ScentGroups {
        int ScentGroupId PK
        nvarchar100 Name UK
        nvarchar500 Description
        bit IsActive
        datetime2 CreatedAt
    }
    Products {
        int ProductId PK
        int CategoryId FK
        int ScentGroupId FK
        nvarchar50 SKU UK
        nvarchar150 Name
        nvarcharMax Description
        nvarchar200 TopNotes
        nvarchar200 HeartNotes
        nvarchar200 BaseNotes
        nvarchar512 ImagePath
        bit IsActive
        datetime2 CreatedAt
        datetime2 UpdatedAt
    }
    ProductVariants {
        int VariantId PK
        int ProductId FK
        nvarchar100 Name "UNIQUE(ProductId, Name)"
        decimal Price "DECIMAL(18,0), CHECK >= 0"
        int Stock "CHECK >= 0"
        bit IsActive
        datetime2 CreatedAt
        datetime2 UpdatedAt
        rowversion RowVersion
    }
    Orders {
        int OrderId PK
        nvarchar50 OrderCode UK
        uniqueidentifier CheckoutRequestId UK
        nvarchar150 RecipientName
        nvarchar20 Phone
        nvarchar500 ShippingAddress
        datetime2 OrderDate
        varchar10 PaymentMethod "DEFAULT COD"
        varchar16 Status "DEFAULT pending"
        decimal Subtotal "DECIMAL(18,0)"
        decimal ShippingFee "DECIMAL(18,0), NULL"
        decimal TotalAmount "DECIMAL(18,0), NULL"
        nvarchar500 Note
    }
    OrderItems {
        int OrderItemId PK
        int OrderId FK
        int VariantId FK
        nvarchar150 ProductNameSnapshot
        nvarchar50 ProductSKUSnapshot
        nvarchar100 VariantNameSnapshot
        decimal UnitPrice "DECIMAL(18,0)"
        int Quantity
        decimal LineTotal "DECIMAL(18,0)"
    }
    OrderStatusHistories {
        int HistoryId PK
        int OrderId FK
        varchar16 OldStatus
        varchar16 NewStatus
        datetime2 ChangedAt
        nvarchar500 Note
    }
```
