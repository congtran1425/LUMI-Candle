# Chạy thử LUMI Candle bằng Docker

Gói web dành cho Docker Linux `amd64`. Để xem thử trên máy cá nhân, dùng Docker Desktop ở chế độ Linux containers hoặc Docker Engine với Compose hỗ trợ `env_file.format: raw`. Bản thử chỉ dùng danh mục mẫu. Image không chứa PostgreSQL, dữ liệu khách hàng, mật khẩu hay cấu hình SMTP cá nhân.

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

## Triển khai PostgreSQL

Gói phát hành cung cấp lumi-migrations.sql dành cho PostgreSQL. Container web cần chuỗi kết nối đến database đã áp dụng migration. Xem [cấu hình máy chủ và quy trình chuyển dữ liệu](postgres/README.md).

## Đóng gói lại từ mã nguồn

Trên máy có Git, PowerShell 7, .NET SDK hỗ trợ `net10.0` và Docker đang chạy, mở PowerShell ở thư mục gốc repo. Script lấy mã ứng dụng từ commit `HEAD`. Hãy chọn thư mục đầu ra mới nằm ngoài repo.

```powershell
./deploy/Publish-Docker.ps1 -OutputDirectory (Join-Path $HOME 'lumi-build-01')
```

Chỉ chuyển thư mục con `release` sang máy đích. Các thư mục `source`, `context` và file tar trung gian dùng cho quá trình build. Tham số `-ContextOnly` dừng sau khi tạo thư mục `context` nếu cần build image trên máy khác.
