# Đóng góp cho LUMI Candle

## Bắt đầu

1. Kiểm tra các issue đang mở hoặc tạo issue để nhóm thống nhất phạm vi. Lỗi bảo mật cần báo qua [kênh riêng](SECURITY.md).
2. Fork repo và tạo nhánh từ `main`. Mở pull request về `main`.
3. Chạy ứng dụng bằng dữ liệu mẫu theo [README](README.md). Mỗi pull request nên giải quyết một vấn đề và giải thích thay đổi ảnh hưởng đến ai.

## Kiểm tra trước khi gửi PR

- Chạy build và bộ kiểm thử liên quan. Với thay đổi về dữ liệu, kiểm tra migration trên DB thử và giữ nguyên migration đã áp dụng ở môi trường dùng chung.
- Với thay đổi giao diện, ghi lại kích thước màn hình hoặc trình duyệt đã thử. Dùng tài khoản và dữ liệu giả lập trong ảnh chụp.
- Nêu cách kiểm tra, hành vi trước và sau thay đổi, cùng các giới hạn còn lại trong PR.
- Giữ chuỗi kết nối, token, khóa riêng, dữ liệu khách hàng, bản sao production và nhật ký chứa dữ liệu thật trong môi trường được cấp quyền.

Nếu bổ sung ảnh, font, âm thanh hoặc video, ghi rõ nguồn và giấy phép cho phép phân phối lại. Khi nguồn là nội dung nhóm tự tạo, ghi người tạo và phạm vi quyền nhóm có thể cấp. Chỉ gửi phần đóng góp mà bạn có quyền cấp phép theo giấy phép của dự án.

Các thay đổi lên website chính thức do người bảo trì đưa qua nhánh `codex/docker-deployment` sau khi kiểm thử. Nhóm ghi nhận góp ý theo [quy tắc ứng xử](CODE_OF_CONDUCT.md).
