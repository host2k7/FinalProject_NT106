# Mã hóa trong đồ án

## Ý tưởng dễ hiểu
- **RSA**: một ổ khóa (khóa công khai, ai cũng được cầm) và một chìa (khóa riêng, chỉ server giữ).
  RSA chậm và chỉ mã hóa được dữ liệu ngắn.
- **AES-GCM**: một chìa dùng chung, rất nhanh, kèm "tem niêm phong" (tag) để phát hiện bị sửa.
- **Mã hóa lai**: dùng RSA để gửi chìa AES, dùng AES để mã hóa dữ liệu.

## 1. Client <-> Server (`Server/SecureChannel.cs`)
1. Client gửi nhãn `SECURE|A` (hoặc `SECURE|M` cho chia sẻ màn hình, để HAProxy định tuyến).
2. Server gửi `KEY|khóa công khai|số ngẫu nhiên`.
3. Client so **dấu vân tay** (SHA-256) của khóa với `CHATAPP_SERVER_KEY_SHA256`. Sai thì ngắt.
4. Client tạo bí mật 32 byte, khóa bằng **RSA-OAEP**, gửi `SECRET|...`.
5. Hai bên dùng **HKDF** tạo 2 khóa AES-256 (mỗi chiều một khóa). Từ đây mọi byte đều mã hóa.

Phục hồi mật khẩu vẫn dùng TLS có sẵn.

## 2. Server <-> Redis (`Server/SecureBus.cs`)
Mỗi tin là một phong bì:
- Nội dung khóa bằng khóa AES mới tạo.
- Khóa AES được khóa bằng **RSA-OAEP** (khóa cụm).
- Cả phong bì được ký bằng **RSA-PSS**: người không có khóa riêng không giả được lệnh (ví dụ `kick`).
- Có mã tin và thời gian: tin cũ hơn 30 giây hoặc gửi lại bị từ chối. Đồng hồ các server phải khớp.

## Cấu hình
| Biến | Nơi đặt | Ý nghĩa |
|---|---|---|
| `CHATAPP_SERVER_KEY` | server | file PEM khóa riêng (chạy 1 server: tự tạo nếu bỏ trống) |
| `CHATAPP_BUS_KEY` | server chạy cụm | file PEM khóa cụm, giống nhau trên mọi server |
| `CHATAPP_SERVER_KEY_SHA256` | client | dấu vân tay, server in ra lúc khởi động |

`deploy/up.sh` tự tạo khóa. Không commit file `.pem`.
Server và client phải cập nhật cùng lúc (bản cũ không kết nối được).

## Giới hạn (nên nói khi bảo vệ)
- Âm thanh cuộc gọi (UDP cổng 10000) **chưa mã hóa**.
- Chưa có forward secrecy: lộ khóa riêng server thì giải mã được lưu lượng đã ghi lại. TLS 1.3 có.
- Đây là giao thức tự viết để học; sản phẩm thật nên dùng TLS (`SslStream`).
- Đây không phải mã hóa đầu cuối: server vẫn đọc được tin nhắn, DB lưu bản rõ.
- Mã hóa nội dung trên Redis, chưa đặt mật khẩu/TLS cho kết nối Redis; Redis không nên mở ra Internet.
