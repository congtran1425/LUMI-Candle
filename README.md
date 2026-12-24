# LUMI Candle

LUMI Candle là website thương mại điện tử bán nến thơm và bộ quà tặng do Nhóm 04 phát triển trong môn Phát triển ứng dụng web. Dự án dùng ASP.NET Core MVC, Razor, Entity Framework Core và PostgreSQL.

**[Trang cửa hàng](https://lumi-candle.congtc145.id.vn/)** · **[Trang quản trị](https://lumi-candle.congtc145.id.vn/admin)** (cần tài khoản quản trị)

- Khách hàng có thể tìm nến theo nhóm hương, chọn biến thể, lưu sản phẩm yêu thích và đặt hàng.
- Quản trị viên quản lý danh mục, tồn kho, đơn hàng, ưu đãi và bài viết Góc thư giãn.
- Checkout hỗ trợ COD và tích hợp ZaloPay Sandbox. Giao dịch Sandbox phục vụ kiểm thử.

## Tài khoản dùng thử

Hai tài khoản hoạt động trên website LUMI. Tài khoản quản trị dùng thử xem số liệu và đơn hàng minh họa. Tài khoản khách dùng thử có thể đăng nhập, duyệt sản phẩm và xem giỏ hàng. Dùng tài khoản riêng khi cần đặt hàng hoặc lưu thay đổi.

| Đăng nhập | Email dùng thử | Mật khẩu công khai |
| --- | --- | --- |
| [Quản trị dùng thử](https://lumi-candle.congtc145.id.vn/admin) | `admin-demo@lumi-candle.example` | `LumiDemoAdmin26!` |
| [Khách dùng thử](https://lumi-candle.congtc145.id.vn/Home/SignIn) | `khach-demo@lumi-candle.example` | `LumiDemoGuest26!` |

## Chạy trên máy phát triển

Cài [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0), Git và PostgreSQL 17 trở lên. Dùng một database PostgreSQL riêng cho LUMI. Tài khoản chạy migration cần quyền tạo đối tượng trong schema và cài extension `unaccent`. Với dữ liệu từ SQL Server, xem [hướng dẫn chuyển dữ liệu](deploy/postgres/README.md).

```sh
git clone https://github.com/congtran1425/LUMI-Candle.git
cd LUMI-Candle
dotnet user-secrets set ConnectionStrings:DefaultConnection "Host=localhost;Database=lumi_candle;Username=<user>;Password=<password>"
dotnet restore
dotnet tool restore
dotnet ef database update
dotnet run
```

Mở địa chỉ được in trong terminal. Migration tạo lược đồ và danh mục mẫu trên cơ sở dữ liệu mới. Để thử quyền Admin bằng tài khoản cục bộ, xem [cách cấp tài khoản và bật xác thực](docs/ISSUE_10_ADMIN_AUTH.md).

Khai báo chuỗi kết nối qua `ConnectionStrings__DefaultConnection` hoặc kho bí mật của môi trường chạy. SMTP và ZaloPay là tùy chọn, mỗi môi trường dùng cấu hình riêng. Xem [hướng dẫn cấu hình email](docs/ISSUE_15_CUSTOMER_PASSWORD_RESET.md) và [hướng dẫn đóng gói Docker](deploy/README.md).

## Kiểm thử

Chọn cơ sở dữ liệu riêng cho kiểm thử, trỏ `ConnectionStrings__DefaultConnection` vào đó và áp dụng migration trước khi chạy bộ tích hợp. Cần Node.js để chạy kiểm thử mô-đun trình duyệt.

```sh
dotnet ef database update
dotnet test tests/DatabaseV1.WebIntegration/DatabaseV1.WebIntegration.csproj --configuration Release
node --test tests/DatabaseV1.Browser/*.test.mjs
```

GitHub Actions kiểm thử trên PostgreSQL 17 và đóng gói bản phát hành từ nhánh triển khai. Xem [hướng dẫn vận hành PostgreSQL](deploy/postgres/README.md).

## Đóng góp

Đọc [hướng dẫn đóng góp](CONTRIBUTING.md), [quy tắc ứng xử](CODE_OF_CONDUCT.md) và [chính sách báo lỗi bảo mật](SECURITY.md). Xem [ghi nhận giấy phép bên thứ ba và quyền đối với tài sản](THIRD_PARTY_NOTICES.md).

## Giấy phép

Mã nguồn và tài liệu kỹ thuật do nhóm đóng góp được cấp phép theo [MIT](LICENSE). Ảnh, video và âm thanh được liệt kê trong [giấy phép tài sản](MEDIA_LICENSE.md) áp dụng CC BY 4.0 trong phạm vi quyền nhóm có thể cấp. Xem [ghi nhận quyền đối với thành phần và tài sản khác](THIRD_PARTY_NOTICES.md).
