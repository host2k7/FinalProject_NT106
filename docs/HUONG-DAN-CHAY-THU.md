# Hướng dẫn chạy thử và test tính năng gửi file / ảnh

Chạy toàn bộ trên **một máy Windows**: 1 server + 2 client, database là SQL Server LocalDB.

## 0. Cần có

- .NET SDK 10 trở lên: `dotnet --list-sdks`
- SQL Server LocalDB (cài kèm Visual Studio, workload "Data storage"): `sqllocaldb info`

## 1. Tạo database (làm một lần)

```powershell
sqllocaldb start MSSQLLocalDB
sqlcmd -S "(localdb)\MSSQLLocalDB" -Q "IF DB_ID('ChatApp') IS NULL CREATE DATABASE ChatApp"
```

Không có `sqlcmd` thì mở **SQL Server Object Explorer** trong Visual Studio → `(localdb)\MSSQLLocalDB` → chuột phải *Databases* → *Add New Database* → `ChatApp`.

Không cần tạo bảng: server tự tạo `TaiKhoan`, `Friendships`, `Conversations`, `ConversationMessages`, `ConversationFiles` khi khởi động.

## 2. Build

Ở thư mục gốc repo:

```powershell
dotnet build Server
dotnet build SampleChatApp\SampleChatApp
```

## 3. Chạy server

```powershell
.\Server\bin\Debug\net10.0-windows\Server.exe
```

Cửa sổ server hiện danh sách log. Nếu hiện hộp thoại "Không khởi động được server" thì LocalDB chưa chạy hoặc chưa tạo DB `ChatApp`.

File nhận được lưu ở `Server\bin\Debug\net10.0-windows\uploads\` (tên file là mã GUID).

## 4. Chạy 2 client (giả lập 2 người)

Mở 2 lần cùng một exe:

```powershell
.\SampleChatApp\SampleChatApp\bin\Debug\net10.0-windows\SampleChatApp.exe
.\SampleChatApp\SampleChatApp\bin\Debug\net10.0-windows\SampleChatApp.exe
```

Trên mỗi cửa sổ:

1. **Đăng ký**: client 1 `alice@test.com`, username `alice`, nametag `0001`; client 2 `bob@test.com`, username `bob`, nametag `0002`. (Nametag phải khác nhau giữa mọi tài khoản.)
2. **Đăng nhập** mỗi cửa sổ một tài khoản.
3. **Kết bạn**: ở alice bấm biểu tượng lời mời kết bạn → *Gửi lời mời* → username `bob`, nametag `0002`. Ở bob mở cùng biểu tượng → *Đồng ý*.
4. Cả hai bấm vào tên người kia trong danh sách *TIN NHẮN TRỰC TIẾP* (phải mở cuộc trò chuyện thì mới nhận tin realtime).
5. **Gửi file**: bấm 📎 bên trái ô nhập → chọn file. Thanh tiến trình chạy phía trên ô nhập; xong thì cả hai bên thấy dòng
   `alice@test.com: 📎 baocao.pdf (1.2 MB)` hoặc `🖼 anh.png (...)` với ảnh.
6. **Nhận file**: double-click vào dòng đó. Ảnh → cửa sổ xem trước (có nút *Lưu ảnh…*); file khác → hộp *Save as*.

## 5. Test tự động

Không cần server:

```powershell
dotnet test Server.Tests          # 6 test: đọc header, đọc đủ N byte, nhận diện ảnh
```

Cần server đang chạy (bước 3):

```powershell
dotnet test SampleChatApp.Tests   # 2 test: code upload/download thật của client
powershell -ExecutionPolicy Bypass -File docs\e2e-file-test.ps1 -UploadsDir .\Server\bin\Debug\net10.0-windows\uploads
```

Script e2e tự tạo 3 tài khoản ngẫu nhiên và kiểm tra 21 điểm, kết thúc bằng `TẤT CẢ PASS`. Nó kiểm tra: upload/download đúng từng byte, thông báo realtime, người ngoài bị chặn, file rỗng, file > 50 MB, sai mật khẩu, tên file chứa ký tự xuống dòng, upload bị ngắt giữa chừng không để lại rác, tên file kiểu `..\..\evil.txt` bị bỏ đường dẫn.

## 6. Checklist test tay trên giao diện

| # | Làm gì | Kết quả đúng |
|---|--------|--------------|
| 1 | alice gửi file PDF ~1 MB | Thanh tiến trình chạy; 2 bên cùng thấy dòng 📎 |
| 2 | bob double-click dòng đó → lưu | File lưu ra mở được, giống bản gốc |
| 3 | alice gửi ảnh PNG/JPG | Dòng 🖼; double-click mở xem trước, *Lưu ảnh…* hoạt động |
| 4 | Gửi file 0 byte (tạo file .txt rỗng) | Báo "File phải lớn hơn 0 byte…", không gửi |
| 5 | Gửi file > 50 MB | Báo lỗi ngay, không gửi |
| 6 | Bấm 📎 khi chưa chọn ai | "Hãy chọn một tài khoản trước khi gửi file." |
| 7 | bob đóng app, alice gửi file, bob mở lại và vào cuộc trò chuyện | File có trong lịch sử, tải được |
| 8 | Đóng server giữa lúc đang gửi file lớn | Client báo "Gửi file thất bại…", app không treo; thư mục `uploads` không còn file `.part` |
| 9 | Gửi file tên tiếng Việt có dấu, có khoảng trắng | Tên hiển thị đúng |

## 7. Chạy trên máy ảo / 2 máy khác nhau

- Máy server: mở cổng TCP **9999** trên firewall. Nếu dùng SQL Server khác LocalDB, đặt biến môi trường trước khi chạy server:
  `setx CHATAPP_SQL_CONNECTION "Server=...;Database=...;User Id=...;Password=...;TrustServerCertificate=True"`
- Máy client: `setx CHATAPP_HOST "<IP public của máy server>"`
- `setx` chỉ có hiệu lực ở cửa sổ/ứng dụng mở **sau** lệnh đó.
