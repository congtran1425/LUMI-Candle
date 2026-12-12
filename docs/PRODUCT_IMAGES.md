# Ảnh sản phẩm LUMI

Mỗi sản phẩm có tối đa một ảnh, dùng chung cho các biến thể. Vào **Admin → Sản phẩm**, chọn **Thêm sản phẩm** hoặc **Sửa**. Chọn ảnh, thay ảnh hoặc gỡ ảnh rồi nhấn **Lưu sản phẩm**. **Hoàn tác** khôi phục ảnh lúc mở biểu mẫu. **Hủy** bỏ toàn bộ thay đổi chưa lưu.

## Nơi lưu ảnh

| Thư mục | Nội dung | Theo dõi bằng Git |
| --- | --- | --- |
| `wwwroot/images/lumi/` | Logo, banner và ảnh trang giới thiệu | Có |
| `wwwroot/images/products/defaults/` | 10 ảnh mẫu đi cùng dự án | Có |
| `App_Data/product-images/` | Ảnh Admin tải lên, tạo tự động ở lần lưu đầu tiên | Không |

SQL Server lưu đường dẫn trong `Products.ImagePath`. Khi gỡ ảnh, trường này về `NULL` và trang khách hàng hiển thị logo LUMI. Ảnh mẫu vẫn nằm trong dự án. Sau khi lưu thành công, hệ thống xóa tệp tải lên cũ nếu sản phẩm khác không còn dùng tệp đó. Nếu ghi SQL thất bại, hệ thống dọn tệp vừa tạo và giữ ảnh cũ.

Máy chủ nhận ảnh tĩnh JPG, JPEG, PNG hoặc WebP tối đa 5 MB (5.242.880 byte), 16 triệu điểm ảnh và 8.192 px mỗi cạnh. Máy chủ đọc nội dung tệp, áp dụng hướng ảnh, thu nhỏ cạnh dài về tối đa 1.600 px và mã hóa lại thành WebP. Mỗi ảnh mới có một URL riêng dạng `/media/products/{guid}.webp`.

## Cập nhật dự án

Chạy tại thư mục gốc rồi khởi động lại ứng dụng.

```powershell
dotnet tool restore
dotnet restore "LUMI Candle.csproj"
dotnet ef database update
```

Migration `MoveProductImagesToDefaults` chỉ chuyển đường dẫn của các ảnh mẫu cũ. Ảnh riêng và các giá trị `NULL` được giữ nguyên. Để xem ảnh từ SQL Server ở phía khách hàng, giữ `Database:UseCustomerCatalog` và `Database:UseCustomerCheckout` ở giá trị `true`.

## Khi triển khai

- Đặt biến môi trường `ProductImages__Directory` trỏ tới thư mục bền vững ngoài thư mục phát hành và ngoài `wwwroot`. Cấp cho ứng dụng quyền đọc, ghi và xóa tại đó. Nếu đổi nơi lưu sau khi đã có ảnh, sao chép các tệp WebP sang thư mục mới và giữ nguyên tên.
- Sao lưu và khôi phục cả SQL Server lẫn thư mục ảnh. Khi chạy nhiều máy chủ, các máy cần dùng chung kho ảnh.
- Bản Development của dự án đang cho phép vào Admin trực tiếp. Chỉ chạy cấu hình này ở máy local. Bật xác thực Admin trước khi cho người khác truy cập.
- Kiểm tra lại ảnh ở danh sách Admin, trang chủ với sản phẩm nổi bật, danh sách sản phẩm, trang chi tiết và giỏ hàng sau khi tải lại.
