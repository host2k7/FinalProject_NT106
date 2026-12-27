# NT106 — Quên mật khẩu bằng OTP email

## 1. Chức năng

Trong app chính **SampleChatApp** (không phải project Client hay DiscordClone cũ), mở màn hình đăng nhập và nhấn **Quên mật khẩu?**

1. Nhập email tài khoản đã đăng ký. Server tìm tài khoản trong `dbo.TaiKhoan` và gửi OTP 6 chữ số đến đúng email trong database.
2. Nhập mã OTP nhận được. Mã có hiệu lực 5 phút; nhập sai 5 lần thì cần xin mã mới.
3. Khi OTP hợp lệ, server trả token phục hồi ngẫu nhiên dùng một lần (hiệu lực 5 phút). Nhập mật khẩu mới (8–128 ký tự, không có khoảng trắng đầu/cuối) và xác nhận.
4. Server dùng lại hàm PBKDF2-SHA256 sẵn có để cập nhật `TaiKhoan.PasswordHash`, sau đó đóng các phiên chat đã mở mà server nhận diện được của tài khoản đó.
5. Quay lại đăng nhập bằng mật khẩu mới. Mật khẩu cũ không còn hợp lệ khi đăng nhập lại.

Không cần bổ sung bảng hoặc cột SQL. Không lưu OTP/token thô trong database hay log. Trạng thái OTP nằm trong RAM của một server, mất khi restart. Sau mỗi lần gửi, cần chờ 60 giây; tối đa 5 yêu cầu cho một tài khoản/giờ, kèm giới hạn theo IP và toàn server. Gửi lại OTP vô hiệu hóa mã/token trước. Nhập email chưa đăng ký vẫn nhận phản hồi chung, không gửi mail. Nếu mail lỗi, server ghi thông báo chung, không ghi OTP.

## 2. Chuẩn bị (Windows, demo trên một máy)

- Visual Studio có workload .NET desktop development và .NET SDK 10 (project gốc dùng `net10.0-windows`).
- LocalDB hoặc SQL Server của nhóm. Nếu chạy LocalDB, tạo database `ChatApp` một lần như hướng dẫn gốc:
  ```powershell
  sqllocaldb start MSSQLLocalDB
  sqlcmd -S "(localdb)\MSSQLLocalDB" -Q "IF DB_ID('ChatApp') IS NULL CREATE DATABASE ChatApp"
  ```
  Nếu không có sqlcmd, tạo database ChatApp từ SQL Server Object Explorer trong Visual Studio. Server sẽ tự tạo các bảng cần thiết.
- Một tài khoản Gmail do nhóm quản lý để **gửi** OTP, bật xác minh 2 bước (2-Step Verification) rồi tạo **App Password** nếu tài khoản Google hỗ trợ. Trang cài đặt: https://myaccount.google.com/apppasswords . Không dùng password đăng nhập Google thông thường. Không gửi App Password qua chat hay commit lên GitHub. Nếu Google không cho tạo App Password (ví dụ chính sách tổ chức), hãy dùng một tài khoản gửi được quản trị viên cho phép; bản này cấu hình SMTP Gmail.
- Tắt server cũ đang chạy cổng 9999. Chạy bản server mới và client mới cùng phiên bản.
- Máy server cần kết nối được smtp.gmail.com:587 (STARTTLS).

## 3. Build và demo nhanh bằng PowerShell

Giải nén file ZIP. Mở Windows PowerShell tại thư mục chứa `Server`, `SampleChatApp`, `docs`.

```powershell
dotnet --list-sdks
dotnet build .\Server\Server.csproj
dotnet build .\SampleChatApp\SampleChatApp\SampleChatApp.csproj
powershell -NoProfile -ExecutionPolicy Bypass -File .\docs\run-password-reset-demo.ps1
```

Lệnh cuối chạy script trong gói này; chỉ bypass chính sách thực thi ở tiến trình đó. Có thể xem nội dung script trước khi chạy. Script sẽ hỏi:

- Gmail dùng gửi OTP.
- App Password của Gmail (nhập ẩn).
- Chuỗi kết nối SQL (nhập ẩn; Enter nếu dùng LocalDB ChatApp).

Script tự tạo chứng chỉ TLS demo, tính SHA-256, đặt biến môi trường, mở server và client local. Chờ server khởi động và không báo lỗi, sau đó:

- Đăng ký tài khoản bằng email bạn có thể nhận thư.
- Nhấn Quên mật khẩu, nhập email tài khoản đó.
- Kiểm tra hộp thư đến/thư rác, nhập OTP, đặt mật khẩu mới.
- Thử đăng nhập: mật khẩu cũ phải không được, mật khẩu mới phải được.

Sau khi tắt hai app, xóa thư mục chứa PFX tạm mà script in ra. Script không lưu App Password hay mật khẩu SQL vào repo. Pin chứng chỉ thay đổi mỗi lần tạo chứng chỉ mới.

## 4. Cấu hình thủ công / server khác máy

Các biến môi trường phải có trước khi chạy app (từ cùng phiên PowerShell hoặc môi trường Visual Studio đã cấu hình).

| Biến | Đặt ở đâu | Ý nghĩa |
| --- | --- | --- |
| CHATAPP_SQL_CONNECTION | Server | Chuỗi kết nối database của nhóm. Mặc định LocalDB ChatApp. |
| CHATAPP_SMTP_EMAIL | Server | Gmail gửi OTP |
| CHATAPP_SMTP_APP_PASSWORD | Server | Google App Password |
| CHATAPP_RESET_CERT_PATH | Server | Đường dẫn PFX chứa chứng chỉ TLS và private key |
| CHATAPP_RESET_CERT_PASSWORD | Server | Mật khẩu PFX |
| CHATAPP_HOST | Client | IP/hostname server; mặc định 127.0.0.1 |
| CHATAPP_RESET_CERT_SHA256 | Client | SHA-256 64 ký tự hex của chứng chỉ TLS server (không phải mật khẩu hoặc private key) |

Chứng chỉ cần còn hạn. Khi cài client trên máy khác, nhận mã pin SHA-256 từ người quản lý server qua kênh tin cậy. Không gửi PFX/private key hoặc App Password cho client. Không tắt kiểm tra chứng chỉ chỉ để kết nối được. Server vẫn dùng TCP 9999; không cần mở thêm cổng phục hồi.

Phần phục hồi dùng preface `PASSWORD_RESET_TLS`, server trả `READY|TLS`, sau đó thực hiện TLS 1.2/1.3 và client kiểm tra pin SHA-256 trước khi gửi yêu cầu Base64 JSON. Có ba lệnh:

| Lệnh | Payload | Kết quả thành công |
| --- | --- | --- |
| RESET_REQUEST | Email | OK\|OTP_SENT |
| RESET_VERIFY | Email, Otp | OK\|OTP_VERIFIED\|token |
| RESET_CONFIRM | Email, ResetToken, NewPassword | OK\|PASSWORD_RESET |

Các lệnh RESET trực tiếp qua kênh TCP cũ không được chấp nhận. Lưu ý: code đăng nhập/chat cũ của nhóm vẫn dùng TCP không có TLS tổng thể. Không mở server demo ra Internet nếu chưa xử lý bảo mật của các luồng cũ. Nên demo trên một máy hoặc mạng riêng được phép. Phản hồi chung cho email chưa đăng ký giảm việc dò tài khoản, nhưng thời gian xử lý SMTP vẫn có thể khác nhau; chưa phải hệ thống phục hồi production hoàn chỉnh. Giới hạn trong RAM không được duy trì qua restart hoặc nhiều instance.

## 5. Kiểm thử

Chạy:
```powershell
dotnet test .\Server.Tests\Server.Tests.csproj --filter FullyQualifiedName~PasswordResetTests
```

File test mới bao gồm 9 ca: OTP/token hợp lệ, giới hạn thử sai, OTP hết hạn, token hết hạn, resend/cooldown, giới hạn theo giờ, email không tồn tại, gửi thư lỗi và token dùng đồng thời.

Kiểm thử tích hợp thủ công sau khi cấu hình SQL/Gmail:
| Ca | Thao tác | Kỳ vọng |
| --- | --- | --- |
| 1 | Email đã đăng ký, OTP hợp lệ, xác nhận mật khẩu đúng | Đổi thành công; mật khẩu cũ không còn đăng nhập được |
| 2 | Nhập OTP sai 5 lần | Mã bị vô hiệu hóa |
| 3 | Đợi 5 phút rồi nhập mã | Mã hết hạn |
| 4 | Bấm gửi lại sau 60 giây | OTP cũ không còn hiệu lực |
| 5 | Nhập email chưa đăng ký | Không gửi mail, không thể xác thực |
| 6 | Mật khẩu dưới 8 ký tự hoặc xác nhận khác | Không cho đổi |
| 7 | Sai chứng chỉ SHA-256 phía client | TLS bị từ chối; không gửi OTP/mật khẩu qua mạng |
| 8 | Bỏ cấu hình App Password hoặc chạy server cũ | Báo cấu hình thiếu hoặc phiên bản chưa hỗ trợ |
| 9 | Sau đổi mật khẩu, đăng nhập/mở chat với mật khẩu mới | Các chức năng cũ vẫn hoạt động |

Trạng thái bàn giao: đã rà soát mã nguồn và chuẩn bị test, nhưng chưa build/chạy WinForms, SQL hoặc gửi email thực tế vì môi trường tạo gói không có .NET SDK/Windows và không có Gmail App Password.

## 6. Các file thêm và sửa — cách đưa lên GitHub

Thêm:
- `Server/PasswordResetService.cs`
- `Server/Server.PasswordReset.cs`
- `SampleChatApp/SampleChatApp/PasswordResetApi.cs`
- `SampleChatApp/SampleChatApp/ForgotPasswordForm.cs`
- `Server.Tests/PasswordResetTests.cs`
- `docs/run-password-reset-demo.ps1`
- `docs/HUONG-DAN-QUEN-MAT-KHAU.md`

Sửa:
- `Server/Server.cs`: nhận preface TLS riêng và đọc chuỗi SQL từ biến môi trường thay vì hardcode.
- `SampleChatApp/SampleChatApp/Start.cs`: gắn sự kiện LinkClicked và sửa CHATAPP_HOST đọc đúng biến môi trường.
- `Server.Tests/Server.Tests.csproj`: bật ImplicitUsings để các test hiện có và test mới dùng các namespace .NET chuẩn.

Các project app SDK tự include file .cs mới nên không cần sửa csproj của Server và SampleChatApp.

Tạo nhánh riêng từ code mới nhất của nhóm, không ghi đè main bằng ZIP:
```powershell
git switch main
git pull
git switch -c feature/forgot-password-otp
```

Copy 7 file mới vào đúng vị trí. Đối chiếu và merge 3 file sửa với code mới nhất, giữ thay đổi mới của bạn bè. Chỉ stage file cần thiết:
```powershell
git add Server/PasswordResetService.cs Server/Server.PasswordReset.cs Server/Server.cs
git add SampleChatApp/SampleChatApp/PasswordResetApi.cs SampleChatApp/SampleChatApp/ForgotPasswordForm.cs SampleChatApp/SampleChatApp/Start.cs
git add Server.Tests/PasswordResetTests.cs Server.Tests/Server.Tests.csproj docs/run-password-reset-demo.ps1 docs/HUONG-DAN-QUEN-MAT-KHAU.md
git diff --cached --stat
git commit -m "Add secure email OTP password recovery"
git push -u origin feature/forgot-password-otp
```
Sau đó mở Pull Request trên GitHub để nhóm review.

**Lưu ý cấu hình cũ:** ZIP gốc có thông tin đăng nhập SQL được hardcode. Bản mới đã bỏ chuỗi đó. Nhóm nên đổi/thu hồi mật khẩu SQL từng xuất hiện trong source, cập nhật cấu hình môi trường và kiểm tra lịch sử Git. Chỉ xóa khỏi file hiện tại không xóa khỏi lịch sử Git. Không push file PFX, mật khẩu hay chuỗi kết nối riêng lên repository. Nếu cần dùng database Azure hiện tại, nhờ người quản lý cung cấp chuỗi kết nối mới qua kênh riêng, không tự sử dụng thông tin cũ.
