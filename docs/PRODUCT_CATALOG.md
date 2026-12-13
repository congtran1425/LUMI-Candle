# Danh mục mẫu và ảnh biến thể

Sau migration `ExpandCandleCatalog`, DB mẫu có **10 sản phẩm, 17 biến thể**. Năm mẫu mới xuất hiện ở các vị trí nổi bật trên trang chủ khi đang bán. Giá và tên phân loại dựa trên [danh mục demo](../Models/CustomerProduct.cs). Tồn kho ban đầu của mỗi mẫu mới là **12 hũ nhỏ và 8 hũ lớn**. Đây là số liệu minh họa, cần đối chiếu trước khi nhận đơn thật.

## Cập nhật DB

1. Sao lưu DB và thư mục ảnh Admin. Kiểm tra kết nối SQL Server của môi trường cần cập nhật.
2. Chạy tại thư mục gốc dự án rồi khởi động lại ứng dụng.

```powershell
dotnet tool restore
dotnet restore "LUMI Candle.csproj"
dotnet ef database update
```

3. Mở `/Home/Products` và `/Admin/Products`. Tìm theo SKU và thử chọn ảnh nhỏ. Kiểm tra ảnh, giá, tồn kho và ảnh khi chuyển sang giỏ hàng.

Trang chủ chỉ có 5 vị trí nổi bật. Nếu trang Admin cũng chỉ hiện 5 mẫu cũ sau khi kéo mã nguồn, kiểm tra `dotnet ef migrations list` trên đúng DB của ứng dụng. Khi `ExpandCandleCatalog` còn ở trạng thái `Pending`, chạy bước 2 rồi tải lại trang. Việc chuyển nhánh Git không tự cập nhật dữ liệu SQL.

[Migration](../Migrations/20261213140730_ExpandCandleCatalog.cs) chỉ thêm SKU còn thiếu và để SQL Server cấp ID. Nếu SKU đã tồn tại, kể cả khi ngừng bán, migration bỏ qua cả sản phẩm lẫn biến thể đó. Danh mục **Nến thơm** và các nhóm hương tương ứng phải đang hoạt động. Nếu tên hoặc trạng thái đã đổi, kiểm tra lại dữ liệu trước khi chạy tiếp.

Với Lavender và Vanilla, chỉ thay đường dẫn PNG mặc định khớp cả SKU lẫn tên biến thể. Giữ lựa chọn đại diện, giá, tồn kho và ảnh tùy chỉnh. Hạ phiên bản migration dữ liệu này vẫn giữ các sản phẩm và đường dẫn ảnh để bảo toàn chỉnh sửa và tham chiếu đơn hàng. Khi quay về bản ứng dụng cũ, cần giữ các tệp ảnh đang được tham chiếu.

## Bộ ảnh Studio của Khôi

14 ảnh WebP của Khôi (1.817 × 2.272 px) bổ sung cho 7 SKU. Có 32 tệp có sẵn trong thư viện Admin, gồm cả 18 tệp ban đầu. Nếu DB đã ở `ExpandCandleCatalog` (#29), chỉ cần cập nhật ứng dụng cùng thư mục ảnh. Không chạy thêm migration cho bộ ảnh này.

- Cột **Tệp trong DB** ghi đường dẫn gốc của #29. Cột **Ảnh Studio** là ảnh hiển thị khi SKU, tên biến thể và tệp gốc đều khớp, biến thể chưa từng được sửa (`UpdatedAt` còn trống) và tệp Studio tồn tại. Khi không khớp, giao diện dùng ảnh đang lưu. Ảnh đại diện đi theo biến thể mà Admin đã chọn.
- Muốn đổi ảnh một biến thể đã chỉnh sửa, vào **Admin → Sản phẩm → Chỉnh sửa**, mở thư viện, chọn tệp rồi lưu. Có thể chọn lại tệp gốc. Việc xem sản phẩm không ghi vào DB.
- Đây là ảnh minh họa tạo bằng AI. Kiểm tra lại hình dáng hũ, nhãn và khối lượng với sản phẩm thật trước khi bán.

## Đối chiếu theo SKU

**Chữ đậm** đánh dấu ảnh đại diện trên DB mẫu mới. Các tệp ở [thư mục ảnh có sẵn](../wwwroot/images/products/defaults/). Tám ảnh WebP 1.254 × 1.254 px do OpenAI ImageGen tạo dựa trên ảnh PNG cùng SKU của dự án. Đây là ảnh minh họa. Ảnh PNG gốc vẫn có thể chọn trong [thư viện Admin](PRODUCT_IMAGES.md).

| SKU | Sản phẩm | Phân loại | Giá mẫu (đ) | Tệp trong DB | Ảnh Studio |
| --- | --- | --- | ---: | --- | --- |
| CANDLE-COF-005 | Saigon Morning Espresso | **150g - Hũ thủy tinh nâu** | 189.000 | CANDLE-COF-005.png | CANDLE-COF-005-150g-studio.webp |
| CANDLE-COF-005 | Saigon Morning Espresso | 250g - Hũ thủy tinh nâu | 269.000 | CANDLE-COF-005-250g.webp | CANDLE-COF-005-250g-studio.webp |
| CANDLE-SAN-006 | Zen Sandalwood & Cedar | **200g - Bấc gỗ** | 239.000 | CANDLE-SAN-006.png | CANDLE-SAN-006-200g-wood-studio.webp |
| CANDLE-SAN-006 | Zen Sandalwood & Cedar | 300g - Bấc gỗ | 329.000 | CANDLE-SAN-006-300g.webp | CANDLE-SAN-006-300g-wood-studio.webp |
| CANDLE-BLD-007 | White Peach & Oolong Tea | **160g - Hũ mờ pastel** | 195.000 | CANDLE-BLD-007.png | CANDLE-BLD-007-160g-studio.webp |
| CANDLE-BLD-007 | White Peach & Oolong Tea | 260g - Hũ mờ pastel | 275.000 | CANDLE-BLD-007-260g.webp | CANDLE-BLD-007-260g-studio.webp |
| CANDLE-BLD-008 | Rainy Forest & Lemongrass | **100g - Hũ thiếc du lịch** | 119.000 | CANDLE-BLD-008.png | CANDLE-BLD-008-100g-tin-studio.webp |
| CANDLE-BLD-008 | Rainy Forest & Lemongrass | 200g - Hũ thủy tinh | 189.000 | CANDLE-BLD-008-200g.webp | CANDLE-BLD-008-200g-glass-studio.webp |
| CANDLE-BLD-009 | Cozy Fireside & Tonka | **220g - Hũ Terrazzo** | 249.000 | CANDLE-BLD-009.png | CANDLE-BLD-009-220g-terrazzo-studio.webp |
| CANDLE-BLD-009 | Cozy Fireside & Tonka | 320g - Hũ Terrazzo | 339.000 | CANDLE-BLD-009-320g.webp | CANDLE-BLD-009-320g-terrazzo-studio.webp |
| CANDLE-LAV-001 | Midnight Lavender | **150g - Bấc cotton** | 189.000 | CANDLE-LAV-001-150g-cotton.webp | CANDLE-LAV-001-150g-cotton-studio.webp |
| CANDLE-LAV-001 | Midnight Lavender | 150g - Bấc gỗ | 209.000 | CANDLE-LAV-001-150g-wood.webp | CANDLE-LAV-001-150g-wood-studio.webp |
| CANDLE-VAN-002 | Warm Vanilla Bean | **150g - Hũ trắng sữa** | 179.000 | CANDLE-VAN-002.png | CANDLE-VAN-002-150g-milk-studio.webp |
| CANDLE-VAN-002 | Warm Vanilla Bean | 250g - Hũ trắng sữa | 259.000 | CANDLE-VAN-002-250g.webp | CANDLE-VAN-002-250g-milk-studio.webp |
| CANDLE-ROS-003 | Velvet Damask Rose | **180g - Hũ gốm** | 219.000 | CANDLE-ROS-003.png | — |
| CANDLE-CIT-004 | Sunny Yuzu & Bergamot | **150g - Bấc cotton** | 169.000 | CANDLE-CIT-004.png | — |
| CANDLE-GFT-010 | Discovery Mini Gift Set | **Hộp quà cơ bản** | 399.000 | CANDLE-GFT-010.png | — |

## Ảnh chụp kiểm thử trên Chrome

[Admin](images/catalog/admin.jpg) · [Thư viện](images/catalog/library.jpg) · [Danh mục 10 sản phẩm](images/catalog/catalog.jpg) · [Bấc cotton](images/catalog/cotton.jpg) · [Bấc gỗ](images/catalog/wood.jpg) · [Màn hình 390 px](images/catalog/mobile.jpg)
