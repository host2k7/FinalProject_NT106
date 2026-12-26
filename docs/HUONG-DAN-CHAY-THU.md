# Hướng dẫn chạy thử và test: gửi file / ảnh, xem trước PDF/Word, giao diện mới

Chạy toàn bộ trên **một máy Windows**: 1 server + 2 client, database là SQL Server LocalDB.

## 0. Cần có

- .NET SDK 10 trở lên: `dotnet --list-sdks`
- SQL Server LocalDB (cài kèm Visual Studio, workload "Data storage"): `sqllocaldb info`
- Microsoft Edge WebView2 Runtime (có sẵn trên Windows 10/11) — dùng để xem PDF/Word trong app. Thiếu thì cửa sổ xem báo lỗi, nút *Lưu…* / *Mở bằng ứng dụng khác* vẫn dùng được.

## 1. Tạo database (làm một lần)

```powershell
sqllocaldb start MSSQLLocalDB
sqlcmd -S "(localdb)\MSSQLLocalDB" -Q "IF DB_ID('ChatApp') IS NULL CREATE DATABASE ChatApp"
```

Không có `sqlcmd` thì mở **SQL Server Object Explorer** trong Visual Studio → `(localdb)\MSSQLLocalDB` → chuột phải *Databases* → *Add New Database* → `ChatApp`.

Không cần tạo bảng: server tự tạo `TaiKhoan`, `Friendships`, `Conversations`, `ConversationMessages`, `ConversationFiles`, `ConversationReads` (đánh dấu đã đọc) khi khởi động.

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
3. **Kết bạn**: ở alice bấm biểu tượng người + (cạnh ô tìm kiếm) hoặc biểu tượng hai người ở thanh trái → *Gửi lời mời* → username `bob`, nametag `0002`. Ở bob mở cùng chỗ → *Đồng ý*.
4. Danh sách bên trái hiện avatar, tên, **tin mới nhất** và giờ; tin chưa đọc có **badge đỏ** và chữ đậm. Tin vẫn đến realtime dù chưa mở cuộc trò chuyện.
5. Bấm vào một người để mở chat. Tin liên tiếp của cùng người (cách nhau ≤ 5 phút) gộp thành một nhóm; có dải ngày *Hôm nay / Hôm qua / dd/MM/yyyy*. Chuột phải vào tin → *Sao chép*.
6. **Gửi file**: bấm nút **+** bên trái ô nhập → chọn file. Thẻ *Đang gửi… %* hiện trong khung chat; xong thì cả hai bên thấy:
   - ảnh ≤ 10 MB: hiện thẳng trong chat (tối đa 320×240), bấm vào để xem lớn;
   - file khác / ảnh lớn: thẻ file có **Xem** (PDF, .docx, ảnh), **Mở**, **Lưu**.
7. **Xem** mở cửa sổ xem ngay trong app (PDF, Word .docx, ảnh). **Mở** mở bằng ứng dụng mặc định của Windows. **Lưu** hỏi nơi lưu.

### Dữ liệu demo có sẵn (tùy chọn)

Khi server đang chạy:

```powershell
powershell -ExecutionPolicy Bypass -File docs\seed-demo.ps1
```

Tạo `alice@demo.local`, `bob@demo.local`, `carol@demo.local` (mật khẩu `Demo123!`), alice–bob đã có tin nhắn, 1 ảnh, 1 PDF, 1 file Word.

## 5. Test tự động

Không cần server:

```powershell
dotnet test Server.Tests                                    # đọc header, đọc đủ N byte, nhận diện ảnh
dotnet test SampleChatApp.Tests --filter Category=Unit      # định dạng giờ, preview, badge, gộp nhóm tin, đọc tin đẩy về
```

Cần server đang chạy (bước 3):

```powershell
dotnet test SampleChatApp.Tests --filter Category=Server    # code upload/download thật của client
powershell -ExecutionPolicy Bypass -File docs\e2e-file-test.ps1 -UploadsDir .\Server\bin\Debug\net10.0-windows\uploads
powershell -ExecutionPolicy Bypass -File docs\e2e-screen-test.ps1    # chia sẻ màn hình (cần chạy seed-demo.ps1 trước)
```

Script chia sẻ màn hình kiểm tra: báo `SCREEN_ON`/`SCREEN_OFF` cho thành viên, mỗi nhóm chỉ 1 người chia sẻ (`ERR|BUSY`), nhiều người cùng xem nhận khung 300 KB nguyên vẹn, người ngoài / sai mật khẩu bị chặn, người chia sẻ dừng thì kết nối xem tự đóng, khung chat có tin "Đã chia sẻ màn hình (thời lượng)." và người khác chia sẻ tiếp được.

Script e2e tự tạo tài khoản ngẫu nhiên, kết thúc bằng `TẤT CẢ PASS`. Nó kiểm tra: upload/download đúng từng byte, tin/file đẩy tới người nhận kể cả khi chưa mở cuộc trò chuyện, text chứa `|` giữ nguyên, danh sách có tin cuối + số chưa đọc (còn sau khi đăng nhập lại, về 0 sau khi mở), sắp xếp theo tin mới nhất, lịch sử tối đa 100 tin, người ngoài bị chặn, file rỗng, file > 50 MB, sai mật khẩu, tên file có ký tự xuống dòng, upload bị ngắt giữa chừng không để lại rác, tên file kiểu `..\..\evil.txt` bị bỏ đường dẫn.

Chụp màn hình tự động (đăng nhập bằng UI Automation, không dùng bàn phím/chuột thật):

```powershell
powershell -ExecutionPolicy Bypass -File docs\ui-screenshot.ps1 -Exe .\SampleChatApp\SampleChatApp\bin\Debug\net10.0-windows\SampleChatApp.exe -Email alice@demo.local -Password Demo123! -OutDir .\shots -Contact bob
```

## 6. Checklist test tay trên giao diện

| # | Làm gì | Kết quả đúng |
|---|--------|--------------|
| 1 | bob gửi tin khi alice đang mở chat với carol | Dòng bob nhảy lên đầu danh sách, hiện tin mới + giờ, badge đỏ tăng |
| 2 | alice bấm vào bob | Badge mất, chat cuộn xuống tin mới nhất |
| 3 | bob gửi 3 tin liền nhau, rồi 6 phút sau gửi tiếp | 3 tin đầu chung 1 nhóm (1 avatar), tin sau thành nhóm mới |
| 4 | Gửi tin rất dài / link dài không dấu cách | Tự xuống dòng trong khung, không tràn ngang |
| 5 | Thu nhỏ cửa sổ (tối thiểu 940×600) | Chữ xuống dòng lại, vẫn ở cuối chat |
| 6 | Cuộn lên đọc tin cũ, bên kia gửi tin mới | Không bị kéo xuống cuối; cuộn xuống thấy tin mới |
| 7 | alice gửi ảnh PNG/JPG nhỏ | Ảnh hiện thẳng trong chat ở cả 2 bên; bấm vào mở cửa sổ xem |
| 8 | Gửi ảnh > 10 MB | Hiện thẻ file (không tự tải), *Xem* vẫn mở được |
| 9 | Gửi PDF, bấm *Xem* | Cửa sổ xem PDF trong app (phóng to, in, tìm được); *Lưu…* và *Mở bằng ứng dụng khác* hoạt động |
| 10 | Gửi file Word .docx, bấm *Xem* | Nội dung (chữ tiếng Việt, bảng) hiện trong cửa sổ xem |
| 11 | Gửi file .docx hỏng (đổi đuôi một file .txt thành .docx), bấm *Xem* | Cửa sổ báo "Không xem trước được…", app không crash |
| 12 | Hai client cùng máy, cả hai cùng mở *Xem* PDF | Cả hai cửa sổ xem đều hiện bình thường |
| 13 | bob đóng app, alice gửi 2 tin, bob mở lại | Dòng alice có badge 2 (lưu trong database) |
| 14 | Gửi file 0 byte / > 50 MB | Báo lỗi, không gửi |
| 15 | Đóng server giữa lúc đang gửi file lớn | Thẻ đang gửi chuyển đỏ "Gửi file thất bại…" (bấm để đóng), app không treo |
| 16 | Gửi file tên tiếng Việt có dấu, có khoảng trắng | Tên hiển thị đúng |
| 17 | alice bấm nút **+** cạnh ô tìm kiếm, đặt tên nhóm, tick bob và carol, bấm *Tạo nhóm* | Nhóm hiện đầu danh sách và tự mở; bob, carol thấy nhóm với tin "Nhóm … đã được tạo." và badge 1 |
| 18 | Nút *Tạo nhóm* khi chưa nhập tên hoặc mới tick 1 bạn | Nút bị khóa, dòng gợi ý báo cần ít nhất 2 bạn |
| 19 | bob gửi tin / file vào nhóm | alice và carol nhận ngay, tên người gửi hiển thị là username (kể cả người chưa là bạn của alice) |
| 20 | dave (không trong nhóm) cố `JOIN` / `HISTORY` / `FILE_GET` với id nhóm | Bị `DENIED` / `ERR|DENIED` |
| 21 | Đóng rồi mở lại app | Nhóm và lịch sử vẫn còn, badge chưa đọc đúng |
| 22 | alice mở nhóm, bấm nút **màn hình** trên thanh tiêu đề | Thanh nổi "Bạn đang chia sẻ màn hình… / Dừng chia sẻ" hiện trên cùng; bob, carol được hỏi "alice đang chia sẻ màn hình… Bạn muốn xem không?" |
| 23 | bob chọn *Yes* | Cửa sổ xem hiện màn hình alice (~5 khung/giây), kéo to nhỏ được |
| 24 | carol bấm nút màn hình khi alice đang chia sẻ | Hỏi "alice đang chia sẻ màn hình. Bạn muốn xem không?" thay vì chia sẻ chồng |
| 25 | alice bấm *Dừng chia sẻ* (hoặc đóng app) | Cửa sổ xem của bob hiện "Đã dừng chia sẻ màn hình."; khung chat nhóm của cả 3 người có tin của alice "Đã chia sẻ màn hình (… giây)." (mở lại app vẫn còn); bob chia sẻ được ngay sau đó |

File tạm khi xem/mở nằm ở `%TEMP%\ChatAppPreview\<pid>`, dữ liệu WebView2 ở `%LOCALAPPDATA%\ChatApp\WebView2\<pid>`; app tự dọn khi thoát và khi khởi động lại.
## 7. Chạy trên máy ảo / 2 máy khác nhau

- Máy server: mở cổng TCP **9999** trên firewall. Nếu dùng SQL Server khác LocalDB, đặt biến môi trường trước khi chạy server:
  `setx CHATAPP_SQL_CONNECTION "Server=...;Database=...;User Id=...;Password=...;TrustServerCertificate=True"`
- Máy client: `setx CHATAPP_HOST "<IP public của máy server>"`
- `setx` chỉ có hiệu lực ở cửa sổ/ứng dụng mở **sau** lệnh đó.
