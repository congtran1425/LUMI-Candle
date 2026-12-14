# Vận hành LUMI với SQL Server Express và Cloudflare Tunnel

Thư mục này dùng cho máy chủ Ubuntu x86-64 chạy Docker Compose. Gói `release` do `deploy/Publish-Docker.ps1` tạo ra chứa image web và script EF. File Compose trong gói đó dành cho xem thử. Khi vận hành hai container, dùng `compose.yaml` trong thư mục `server` này.

## Tổ chức thư mục

Dùng thư mục riêng của LUMI, chỉ cấp quyền cho tài khoản vận hành. Đặt từng bản phát hành tại `releases/<commit>`. Chép `compose.yaml`, `init-files.py`, `migrate.py` và `sqlcmd.sh` vào `runtime/`. Giữ nguyên `runtime/sql-data`, `runtime/keys` và `runtime/secrets` qua mọi lần nâng cấp. SQL chỉ tham gia mạng Docker nội bộ `storage`. Web sử dụng tài khoản SQL `lumi_web` để đọc và ghi dữ liệu trong `LumiCandleDb`.

Trong `runtime/.env`, khai báo tên image web, image SQL Server 2022 theo digest, tên miền, IP LAN của máy chủ, subnet Docker chưa được dùng và địa chỉ gateway thuộc subnet đó. Giá trị tham khảo dưới đây cần được thay trước khi chạy.

```dotenv
LUMI_IMAGE=lumi-candle:<commit>
SQL_IMAGE=mcr.microsoft.com/mssql/server@sha256:<digest>
PUBLIC_HOST=lumi.example.org
LAN_IP=10.42.0.1
EDGE_SUBNET=172.29.116.0/28
GATEWAY=172.29.116.1
```

Chỉ thêm `ACCEPT_EULA=Y` sau khi chủ máy chủ chấp thuận [điều khoản SQL Server](https://go.microsoft.com/fwlink/?LinkId=746388). Cần tải image SQL Server trên máy trước khi chạy Compose. Cấu hình chỉ dùng image đã có trên máy.

## Khởi tạo một lần

Thực hiện trong `runtime/`. Thay `fb07d6c` bằng mã bản web cần cài. Script khởi tạo sinh mật khẩu riêng và giới hạn quyền đọc tệp. Không chép các tệp này vào Git hoặc gói phát hành.

```bash
RELEASE=../releases/fb07d6c
(cd "$RELEASE" && sha256sum -c SHA256SUMS)
sudo docker image load -i "$RELEASE"/lumi-candle-*-linux-amd64.tar.gz
sudo python3 init-files.py
sudo docker compose config -q
sudo docker compose up -d --wait sql
sudo python3 migrate.py "$RELEASE/lumi-migrations.sql"
sudo docker compose up -d web
sudo docker compose ps
```

Kiểm tra trang chủ, `/Home/CheckoutCatalog`, hồ sơ và đơn COD từ máy khác trong LAN qua `http://<LAN_IP>:17230`. Chỉ dùng dữ liệu thử trên HTTP nội bộ. Khi đăng nhập bằng tài khoản thật, dùng địa chỉ HTTPS công khai.

## Ảnh sản phẩm khi nâng cấp từ bản cũ

Image web phải chứa `libSkiaSharp.so` cho Linux x64. Các ảnh mặc định trong `wwwroot/images/products/defaults` đi cùng image. Ảnh do Admin tải lên nằm trong `runtime/product-images`, gắn vào `/app/App_Data/product-images` để dữ liệu tồn tại qua các lần thay container. Ảnh đánh giá được lưu riêng trong
`runtime/review-images` và gắn vào `/app/App_Data/review-images`. Khi nâng cấp một
runtime cũ, tạo thư mục này với UID/GID 1654 và quyền 0700 trước khi chạy Compose.

Với máy đã chạy trước khi có thư viện ảnh, sao lưu cơ sở dữ liệu, tệp ảnh nếu có và cấu hình hiện tại. Trong `runtime/`, kiểm tra UID của tài khoản `app` trong image mới. Nếu là 1654 và chưa có thư mục ảnh, chạy `sudo install -d -m 700 -o 1654 -g 1654 product-images` rồi cập nhật Compose. Giữ nguyên thư mục nếu đã có ảnh và kiểm tra quyền ghi từ container. Không chạy lại `init-files.py` trên hệ thống đang dùng.

Tạm dừng ghi trong lúc áp dụng migration chuyển đường dẫn ảnh. Khi khôi phục, dùng đúng cặp bản sao SQL và thư mục ảnh của cùng thời điểm. Kiểm tra lại ảnh ở trang chủ, danh sách và chi tiết sản phẩm sau khi nâng cấp.

## Cloudflare Tunnel

Dùng tunnel riêng. Trong bản sao của `tunnel.yml.example`, thay UUID và hostname bằng giá trị của LUMI. Dịch vụ `cloudflared-lumi.service` dùng systemd LoadCredential để đọc `/etc/cloudflared-lumi/config.yml` và `/etc/cloudflared-lumi/tunnel.json`, đều do root quản lý. Chỉ đưa chứng thực của tunnel LUMI lên server. Giữ chứng thực quản lý tài khoản Cloudflare ở máy quản trị. Chỉ định tuyến tên miền sau khi kiểm tra LAN thành công.

Tên miền công khai dùng HTTPS, thông qua `cloudflared` trỏ tới `http://127.0.0.1:17230`. Ứng dụng xử lý header chuyển tiếp cho tên miền này từ gateway đã chỉ định. Khi đổi subnet, cập nhật cả `GATEWAY`. Không mở 1433, 80 hay 443 trên router cho cấu hình này.

## Kiểm tra và cập nhật

```bash
sudo docker compose ps
sudo docker compose logs --tail=30 web
sudo sh sqlcmd.sh -d LumiCandleDb -Q "SELECT MigrationId FROM dbo.__EFMigrationsHistory"
systemctl is-active cloudflared-lumi.service
```

Trước khi nâng cấp, tạo bản sao lưu với tên mới và kiểm tra bản sao. Thư mục backup nằm trong `runtime/sql-data/backup`. Sao lưu trên cùng ổ đĩa chưa bảo vệ được khi ổ đĩa hỏng.

```bash
sudo docker compose exec -T sql mkdir -p /var/opt/mssql/backup
bak="/var/opt/mssql/backup/lumi-$(date -u +%Y%m%dT%H%M%SZ).bak"
sudo sh sqlcmd.sh -d master -Q "BACKUP DATABASE [LumiCandleDb] TO DISK=N'$bak' WITH COPY_ONLY, CHECKSUM"
sudo sh sqlcmd.sh -d master -Q "RESTORE VERIFYONLY FROM DISK=N'$bak' WITH CHECKSUM"
```

Kiểm tra SHA-256, nạp image mới, xem lại script SQL và lên lịch tạm dừng ghi khi migration yêu cầu. Chạy `sudo python3 migrate.py "$RELEASE/lumi-migrations.sql"` cho bản mới rồi cập nhật `LUMI_IMAGE` trong `.env`. Dùng `sudo docker compose up -d --no-deps web` để thay riêng web. Không chạy lại `init-files.py` trên dữ liệu đã tồn tại.

Nếu schema cũ còn tương thích, có thể đổi lại tag web trước đó và tạo lại riêng web. Nếu schema không tương thích, cần kế hoạch phục hồi riêng để tránh ghi đè đơn hàng mới.

## Triển khai bằng GitHub Actions

Workflow [CI](../../.github/workflows/ci.yml) kiểm thử ứng dụng và migration bằng SQL Server trên GitHub khi cập nhật `main`, `codex/docker-deployment` hoặc mở pull request vào một trong hai nhánh. Muốn phát hành, đưa các thay đổi đã duyệt vào `codex/docker-deployment`. Sau khi kiểm thử đạt trên nhánh này, GitHub đóng gói artifact `lumi-release-<full-sha>` gồm image, danh sách migration, SQL và checksum. Nếu cần tạo lại gói, chọn `codex/docker-deployment` khi bấm **Run workflow**.

Trên server LUMI, `lumi-release.timer` chạy bộ tải định kỳ. Bộ tải lấy SHA hiện tại của `codex/docker-deployment`, đối chiếu lượt CI thành công từ chính nhánh đó rồi xác minh tên artifact và checksum trước khi gọi script rollout. Trong lúc nâng cấp schema, script dừng riêng web, tạo và kiểm tra backup SQL rồi thay image. Khi khởi động web mới thất bại, script cố gắng khôi phục image web trước đó. Tương thích của web cũ với schema mới vẫn cần được kiểm tra khi thiết kế migration.

Cài các tệp đã duyệt từ checkout trên máy chủ. Dùng GitHub fine-grained token giới hạn vào repo LUMI với quyền đọc Actions và Contents. Lưu token vào `/etc/lumi-release/github.token` do root quản lý và đặt quyền 0600.

~~~bash
sudo install -d -m 0755 /usr/local/libexec
sudo install -d -m 0700 /etc/lumi-release
sudo install -m 0755 deploy/server/pull-release.py /usr/local/libexec/lumi-pull-release
sudo install -m 0755 deploy/server/rollout-release.sh /usr/local/libexec/lumi-rollout-release
sudo install -m 0644 deploy/server/lumi-release.service deploy/server/lumi-release.timer /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now lumi-release.timer
sudo systemctl start lumi-release.service
~~~

Theo dõi lần triển khai gần nhất bằng `sudo journalctl -u lumi-release.service -n 80 --no-pager` và xem lịch chạy bằng `systemctl list-timers lumi-release.timer`. Để tạm dừng tự động cập nhật, chạy `sudo systemctl stop lumi-release.timer`. Khi token hết hạn, thay tệp credential rồi chạy lại service.
