# Ảnh sản phẩm LUMI

## Quản lý ảnh

Trong **Admin → Sản phẩm**, mở **Thư viện ảnh** để xem, tìm theo tên tệp hoặc lọc theo nguồn ảnh. Để gắn ảnh, mở một thẻ sản phẩm, chọn **Chỉnh sửa** rồi chọn **Thay ảnh** ở dòng biến thể. Khi tạo sản phẩm, dùng **Chọn ảnh**.

- Mỗi biến thể đang bán cần một ảnh. Nhiều biến thể, kể cả biến thể của các sản phẩm khác nhau, có thể dùng chung tệp.
- Chọn **Ảnh đại diện** trên dòng biến thể muốn hiển thị đầu tiên. Khi có biến thể đang bán, ảnh đại diện phải thuộc một trong các biến thể đó.
- **Gỡ ảnh** chỉ bỏ liên kết. Muốn lưu, chọn ảnh thay thế hoặc bỏ chọn **Đang bán** ở biến thể đó. **Hoàn tác** đưa ảnh về trạng thái lúc mở biểu mẫu.
- **Lưu sản phẩm** ghi các thay đổi vào SQL Server. **Hủy** bỏ thay đổi trên sản phẩm. Ảnh mới tải lên được lưu ngay trong thư viện, nên vẫn có thể dùng lại nếu hủy.
- Để xóa tệp đã tải lên, lưu các thay đổi trước rồi vào **Thư viện ảnh → Có thể xóa**. Nút **Xóa tệp** yêu cầu xác nhận. Máy chủ kiểm tra lại cả ảnh đại diện và ảnh của mọi biến thể, kể cả những biến thể đã ngừng bán.

## Giao diện khách hàng

Trang chủ, danh sách và kết quả tìm kiếm dùng ảnh đại diện. Giá “Từ” là giá thấp nhất trong các biến thể đang bán. Trang chi tiết mở đúng biến thể đại diện cùng giá và tồn kho của biến thể đó. Bấm ảnh nhỏ hay chọn phân loại đều cập nhật ảnh lớn, giá và tồn kho, đồng thời đưa số lượng về 1. Biến thể hết hàng vẫn xem được nhưng không thể thêm vào giỏ. Giỏ hàng dùng ảnh của phân loại đã chọn.

## Vùng lưu trữ

| Thư mục | Quyền trong thư viện Admin | Theo dõi bằng Git |
| --- | --- | --- |
| `wwwroot/images/lumi/` | Chứa logo, banner và ảnh giao diện. Không xuất hiện trong thư viện | Có |
| `wwwroot/images/products/defaults/` | Xem và chọn ảnh có sẵn, không sửa hoặc xóa tệp gốc | Có |
| `App_Data/product-images/` | Tải lên, dùng lại và xóa tệp chưa được sử dụng | Không |

Thư viện chỉ liệt kê ảnh trực tiếp trong hai thư mục sản phẩm. Nếu chép thêm ảnh vào thư mục `defaults` trên máy chạy ứng dụng, mở lại thư viện để cập nhật danh sách. Nên đưa ảnh có sẵn vào Git để giữ chúng qua các lần phát hành.

Ảnh tải lên phải là JPG, JPEG, PNG hoặc WebP tĩnh, tối đa 5 MB (5.242.880 byte), 16 triệu điểm ảnh và 8.192 px mỗi cạnh. Máy chủ áp dụng hướng ảnh, thu nhỏ cạnh dài về tối đa 1.600 px và mã hóa lại thành WebP với URL `/media/products/{guid}.webp`. Tên tệp gốc trên máy cá nhân không được dùng làm đường dẫn lưu trữ.

## Cập nhật dữ liệu

Sao lưu SQL Server và thư mục ảnh. Chạy tại thư mục gốc rồi khởi động lại ứng dụng.

```powershell
dotnet tool restore
dotnet restore "LUMI Candle.csproj"
dotnet ef database update
```

Migration `VariantProductImages` nối tiếp `MoveProductImagesToDefaults`. Mỗi biến thể kế thừa đường dẫn hiện tại của sản phẩm trong `ProductVariants.ImagePath`. Cột `ProductVariants.IsCover` đánh dấu biến thể đại diện, kể cả khi hai biến thể dùng chung tệp. Lần đầu nâng cấp ưu tiên biến thể đang bán có giá thấp nhất, sau đó theo mã biến thể. Khi Admin lưu sản phẩm, hệ thống cập nhật `Products.ImagePath` theo ảnh đại diện trong cùng giao dịch.

Migration `Issue26CatalogImagesSafeSeed` nối tiếp `VariantProductImages`: thêm 5 SKU mới và gắn ảnh WebP riêng cho 14 biến thể. Migration đối chiếu sản phẩm theo SKU và biến thể theo tên; có thể chạy lại mà không nhân đôi dữ liệu. Biến thể đã tồn tại chỉ được cập nhật ảnh khi đường dẫn còn trống hoặc đang trỏ tới ảnh mặc định cũ, giữ ảnh tải lên/tùy chỉnh và tồn kho hiện tại. Ảnh đại diện đồng bộ vào `Products.ImagePath`. Các ảnh biến thể có sẵn đặt tại `wwwroot/images/products/defaults/` theo mẫu `{SKU}-{mã-biến-thể}.webp`.

Nếu dữ liệu cũ thiếu ảnh, migration giữ nguyên giá trị trống. Admin cần chọn ảnh thật cho các biến thể đang bán trước khi lưu lại. Hoàn tác migration sẽ mất liên kết ảnh riêng của từng biến thể nhưng giữ lại đường dẫn ảnh đại diện trong `Products`.

## Khi triển khai

- Đặt `ProductImages__Directory` trỏ tới thư mục lưu trữ bền vững ngoài thư mục phát hành và ngoài `wwwroot`. Chỉ cấp quyền ghi, xóa trong thư mục dành riêng cho ảnh tải lên. Sao chép các tệp WebP hiện có và giữ nguyên tên khi chuyển nơi lưu.
- Các máy chạy cùng ứng dụng phải dùng chung kho ảnh và database. Sao lưu và khôi phục cả hai.
- Giữ `Database:UseCustomerCatalog` và `Database:UseCustomerCheckout` ở giá trị `true` để dùng dữ liệu SQL.
- Cấu hình Development cho phép vào Admin trực tiếp trên máy local. Luôn bật xác thực Admin khi triển khai cho người khác truy cập.
