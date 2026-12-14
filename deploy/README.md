# Chạy thử LUMI Candle bằng Docker

Gói web dành cho Docker Linux `amd64`. Để xem thử trên máy cá nhân, dùng Docker Desktop ở chế độ Linux containers hoặc Docker Engine với Compose hỗ trợ `env_file.format: raw`. Bản thử chỉ dùng danh mục mẫu. Image không chứa SQL Server, dữ liệu khách hàng, mật khẩu hay cấu hình SMTP cá nhân.

## Mở bản xem thử

Giải nén gói vào một thư mục riêng. Mở terminal tại thư mục có `compose.yaml` và `preview.env`. Nếu đã nạp đúng image, có thể bỏ qua lệnh `docker image load`.

**Windows PowerShell**

```powershell
docker image load --input (Get-Item .\lumi-candle-*-linux-amd64.tar.gz).FullName
docker compose -p lumi-preview --env-file preview.env up -d
```

**Ubuntu**

```bash
sha256sum -c SHA256SUMS
sudo docker image load --input ./lumi-candle-*-linux-amd64.tar.gz
sudo docker compose -p lumi-preview --env-file preview.env up -d
```

Mở [trang chủ](http://127.0.0.1:17230/) trên **chính máy chạy Docker**. Compose chỉ lắng nghe trên loopback. Nếu chạy ở server, địa chỉ này trên laptop sẽ trỏ về laptop. Có thể đổi cổng bằng cách thêm `LUMI_PORT=17232` vào `preview.env` sau khi kiểm tra SHA256.

Bản thử hiển thị sản phẩm, giỏ hàng và các biểu mẫu. Đăng nhập, đăng ký, lưu hồ sơ, đặt hàng thật và gửi email cần dịch vụ bên ngoài. Tránh nhập dữ liệu cá nhân vào bản thử. Dừng bản thử bằng lệnh sau, thêm `sudo` trên Ubuntu nếu cần.

```bash
docker compose -p lumi-preview --env-file preview.env down
```

## Khi đã có SQL Server

1. Tạo hoặc chọn cơ sở dữ liệu SQL Server riêng cho LUMI. Sao lưu nếu có dữ liệu cũ. Kiểm tra rồi chạy `lumi-migrations.sql` trên đúng database bằng SSMS hoặc sqlcmd. File này đối chiếu lịch sử migration của EF Core. Container web không tự tạo DB hay chạy migration.
2. Tạo file `lumi.env` riêng trên máy chủ, chỉ cho người vận hành đọc. Đặt `ConnectionStrings__DefaultConnection` trỏ đến SQL Server mà container truy cập được. LocalDB của Windows và `localhost` trong container không trỏ đến SQL Server của máy chủ. Dùng mỗi dòng một cặp `TÊN=giá trị`, không bọc toàn bộ giá trị bằng dấu nháy. Giữ các cờ Database mặc định và không dùng `preview.conf` cho dữ liệu thật.
3. Tạo `release.env` chỉ chứa dòng `LUMI_IMAGE=...` sao chép từ `preview.env`. Chạy `docker compose -p lumi-candle --env-file release.env up -d` sau khi dừng bản thử. File `lumi.env` là cấu hình mặc định của dịch vụ web. Không đưa hai file cấu hình thật vào gói phát hành hay Git.
4. Khi dùng quên mật khẩu, cấu hình `PasswordReset__PublicOrigin` bằng địa chỉ HTTPS thực, cùng với `Email__Smtp__Host`, `Email__Smtp__Port`, `Email__Smtp__EnableSsl`, `Email__Smtp__From`, `Email__Smtp__Username` và `Email__Smtp__Password` trong môi trường chạy. Thử lại liên kết từ thiết bị nhận email.
5. Trước khi cho người dùng truy cập, cần thiết lập HTTPS, kiểm tra proxy, sao lưu DB và bảo vệ volume `keys`. ASP.NET Core lưu khóa Data Protection trong volume này qua các lần tạo lại container. Bản thử chưa cấu hình mã hóa khóa khi lưu. Giữ nguyên tên project Compose và không xóa volume khi nâng cấp.

## Đóng gói lại từ mã nguồn

Trên máy có Git, PowerShell 7, .NET SDK hỗ trợ `net10.0` và Docker đang chạy, mở PowerShell ở thư mục gốc repo. Script lấy mã ứng dụng từ commit `HEAD`. Hãy chọn thư mục đầu ra mới nằm ngoài repo.

```powershell
./deploy/Publish-Docker.ps1 -OutputDirectory (Join-Path $HOME 'lumi-build-01')
```

Chỉ chuyển thư mục con `release` sang máy đích. Các thư mục `source`, `context` và file tar trung gian dùng cho quá trình build. Tham số `-ContextOnly` dừng sau khi tạo thư mục `context` nếu cần build image trên máy khác.
