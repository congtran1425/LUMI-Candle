# Chuyển LUMI Candle sang PostgreSQL

PostgreSQL 17 dùng volume riêng. Web lắng nghe trên loopback cổng 17230 để reverse proxy chuyển tiếp. PostgreSQL vẫn nằm trong mạng Docker nội bộ. Cấu hình bộ nhớ trong Compose là mức khởi điểm cho môi trường nhẹ. Theo dõi bộ nhớ của ứng dụng, PostgreSQL và các dịch vụ cùng máy trước khi làm mới DNS.

## Chuẩn bị

1. Tạo thư mục vận hành riêng. Sao chép `compose.yaml` và tạo `.env` với `POSTGRES_DB`, `LUMI_IMAGE`, `PUBLIC_HOST`, `EDGE_SUBNET` và `EDGE_GATEWAY`. Chọn subnet không trùng mạng Docker đang sử dụng. Đặt thư mục bí mật ở chế độ 0700.
2. Tạo `secrets/postgres_admin` chứa mật khẩu riêng cho tài khoản quản trị PostgreSQL. Tạo `secrets/web.json` chứa cấu hình Production, trong đó `ConnectionStrings.DefaultConnection` trỏ đến `Host=postgres;Database=<db>;Username=lumi_web;Password=<secret>;Maximum Pool Size=10`. Cấp quyền đọc đúng UID của ứng dụng và kiểm tra cài đặt SMTP, ZaloPay, Data Protection theo hồ sơ triển khai.
3. Giữ tài khoản quản trị hoặc vai trò migration có quyền tạo lược đồ. Cấp cho `lumi_web` quyền đọc và ghi các bảng ứng dụng, quyền dùng sequence và các hàm cần thiết. Tài khoản web không cần quyền quản trị, tạo cơ sở dữ liệu hay đổi schema.

## Sao chép dữ liệu từ SQL Server

Chạy công cụ một lần từ môi trường kết nối được cả hai cơ sở dữ liệu qua mạng tin cậy. Dùng bản sao SQL Server hoặc tạm dừng ghi trong lần chuyển chính thức. Đặt `LUMI_SQLSERVER_SOURCE`, `LUMI_POSTGRES_ADMIN` và `LUMI_POSTGRES_IMPORT_DATABASE` trong môi trường riêng. Tên database đích phải bắt đầu bằng `lumi_import_` và chưa tồn tại.

```sh
dotnet run --project tools/PostgresImport --configuration Release
```

Công cụ áp dụng lược đồ PostgreSQL, nhập các bảng theo quan hệ khóa ngoại và đối chiếu số dòng cùng tổng tiền đơn. Nó giữ mã bản ghi, mật khẩu đã băm, trạng thái đơn và chuỗi ID. Cột tính toán và marker phiên bản dòng được PostgreSQL tạo lại. Các file ảnh, khóa Data Protection và bí mật môi trường cần được chuyển riêng với quyền truy cập tương ứng.

Nếu nhập dữ liệu thất bại, lưu lại thông tin lỗi và chọn một cơ sở dữ liệu đích mới để chạy lại. Không dùng bản nhập thất bại để phục vụ khách.

## Kiểm tra và cắt chuyển

- Khôi phục thử một bản sao lưu SQL Server trước khi chuyển. Sau khi nhập, kiểm tra tài khoản, ảnh sản phẩm, bài viết, đơn cũ, tồn kho và thử luồng checkout trong môi trường cô lập.
- Khi sẵn sàng cắt chuyển, dừng ghi trên LUMI cũ, đồng bộ lại DB và các tệp thay đổi. Kiểm tra HTTPS, callback, Admin và các trang công khai qua địa chỉ VPS trước khi chuyển DNS.
- Giữ bản sao lưu đã xác minh ngoài máy cũ. Nếu cần quay lại sau khi VPS nhận đơn mới, đối chiếu dữ liệu phát sinh trước khi cho máy cũ ghi lại.
