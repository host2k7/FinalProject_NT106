# Làm lại giao diện + xem trước file + preview tin nhắn mới nhất + chưa đọc — thiết kế

Ngày: 2026-12-20 · Nhánh nền: `2026-12-19-file-transfer` (tính năng gửi file đã xong, đã chạy thử thật)

## 1. Mục đích

Người dùng đã chạy thử app sau khi có gửi file. Phản hồi: khung chat còn thô (mỗi tin một dòng chữ, tên file dài tràn, hiện email), không xem trước được file, màu sắc lệch nhau (xanh dương / xanh lá / trắng ngà), icon đen trên nền sáng. Mục tiêu: app trông và dùng như một ứng dụng nhắn tin thật (Discord/Messenger) để demo và bảo vệ đồ án NT106, mà nhóm vẫn đọc hiểu và giải thích được code (C#/WinForms).

## 2. Mục tiêu

1. **Xem trước file trong app**: ảnh hiện ngay trong khung chat; PDF và `.docx` xem được trong cửa sổ xem tài liệu của app.
2. **Danh sách cuộc trò chuyện kiểu Messenger**: mỗi bạn bè có tin nhắn mới nhất, giờ, xếp mới nhất lên đầu, cập nhật realtime.
3. **Chưa đọc lưu bền** (qua cả khi tắt app): tên/preview in đậm + huy hiệu số tin chưa đọc.
4. **Khung chat dễ đọc**: nhóm tin theo người gửi, khoảng cách hợp lý, dải ngày, username thay email, giờ gửi.
5. **Icon hợp nền tối** và **toàn bộ giao diện** (chat, đăng nhập/đăng ký, lời mời kết bạn, thông tin tài khoản) dùng chung một bảng màu tối kiểu Discord; cửa sổ chính co giãn được.

## 3. Không làm (non-goals)

- Xem trong app cho `.doc` đời cũ, Excel, PowerPoint → chỉ có **Mở** (ứng dụng mặc định) và **Lưu**.
- Gọi thoại/video/sao chép: **giữ 3 nút ở header** (người dùng quyết định), chỉ đổi icon, vẫn không có chức năng.
- Chat nhóm, sửa/xóa tin, "đang nhập…", âm thanh/thông báo Windows, tìm trong nội dung tin, thumbnail tạo phía server, cache ảnh lưu đĩa giữa các lần mở app.
- Tải tin cũ hơn 100 tin gần nhất.

## 4. Không được xảy ra (anti-goals)

- Giao diện đứng hình khi tải lịch sử, ảnh, tài liệu — mọi thao tác mạng/đĩa chạy ngoài luồng UI.
- Làm hỏng luồng đang chạy: đăng ký, đăng nhập, kết bạn, chat chữ, gửi/nhận file (test e2e hiện có phải vẫn pass sau khi cập nhật định dạng).
- App crash nếu máy thiếu WebView2 Runtime hoặc file `.docx` hỏng → báo lỗi gọn, vẫn còn **Mở**/**Lưu**.
- Hai client chạy trên cùng một máy (cách demo hiện tại) xung đột nhau.

## 5. Ràng buộc

- .NET 10 WinForms, Windows 10/11. Server giữ cổng 9999, giao thức dòng `LỆNH|base64(json)` hiện có.
- Thư viện mới được phép: `Microsoft.Web.WebView2` và `Mammoth` (đã chốt với người dùng). Không thêm thư viện nào khác.
- Server tự tạo bảng/cột mới kiểu `IF … IS NULL` như các bảng hiện có (chạy được trên DB cũ lẫn LocalDB mới).

## 6. Các cách đã cân nhắc

1. **Khung chat WinForms tự vẽ + cửa sổ xem tài liệu dùng WebView2 (PDF) và Mammoth (.docx → HTML) — ĐÃ CHỌN.** Nhóm vẫn chỉ cần hiểu C#/WinForms; chạy ổn trên mọi máy Win10/11. Giá: `.doc`/Excel/PPT không xem trong app; Word hiển thị đúng nội dung nhưng không giống 100% bố cục trang.
2. Toàn bộ khung chat là HTML trong WebView2 — đẹp nhất, dễ căn chỉnh nhất, nhưng logic chat chia đôi C#/JS, nhóm phải giải thích thêm HTML/JS. Bỏ.
3. Trình xem trước có sẵn của Windows (Explorer preview handler) — không thêm thư viện, xem được cả Office, nhưng phụ thuộc máy có cài Office và COM interop dễ crash. Bỏ.

Chưa đọc: chọn **lưu trong DB** (thay vì chỉ trong phiên chạy) — người dùng chọn, vì "giống Facebook" nghĩa là mở app vẫn thấy số chưa đọc.

## 7. Thay đổi server và giao thức (đã quyết)

**DB** (tự tạo nếu chưa có):
- Bảng `ConversationReads(conversation_id INT, user_email NVARCHAR(320), last_read_message_id BIGINT NOT NULL, PRIMARY KEY(conversation_id, user_email))`.

**Đánh dấu đã đọc** (server tự làm, client không cần lệnh mới):
- Khi session `JOIN` một conversation → `last_read_message_id` của user đó = id tin lớn nhất của conversation.
- Khi server đẩy một tin tới session của user X mà session đó đang ở đúng conversation (đã JOIN) → cập nhật `last_read` của X tới tin đó.
- Số chưa đọc của X trong conversation = số tin có `message_id > last_read` và `sender_email <> X` (không có dòng `ConversationReads` → tính từ đầu).

**Đẩy tin realtime tới mọi session của cả hai người**, không chỉ session đang mở phòng (để cập nhật preview/chưa đọc). Định dạng mới (thêm `convId` và giờ UTC do server sinh, phần có thể chứa `|` luôn đứng cuối):
- `MSG|<convId>|<senderEmail>|<sentAtUtc ISO-8601 "o">|<text>`
- `FILE|<convId>|<senderEmail>|<sentAtUtc>|<fileId>|<size>|<name>`

Session của người nhận đang không mở phòng đó vẫn nhận dòng trên (client dùng để cập nhật danh sách); tin vẫn chỉ tính là đã đọc theo quy tắc ở trên.

**`CONTACTS`** — mỗi phần tử thêm: `ConversationId` (int?, null nếu chưa từng nhắn), `LastText` (string?), `LastIsFile` (bool), `LastSenderEmail` (string?), `LastAt` (DateTime? UTC), `UnreadCount` (int). Server sắp xếp: `LastAt` giảm dần, chưa có tin xuống cuối theo username.

**`HISTORY`** — chỉ trả **100 tin gần nhất**, theo thứ tự cũ → mới; mỗi phần tử thêm `SentAt` (DateTime UTC).

`FILE_UP`/`FILE_GET` giữ nguyên. `docs/e2e-file-test.ps1` và `SampleChatApp.Tests` cập nhật theo định dạng push mới.

## 8. Giao diện (đã quyết)

**Bảng màu** (một lớp `Theme` dùng chung cho mọi form):
nền thanh điều hướng `#1E1F22`, danh sách `#2B2D31`, khung chat `#313338`, ô nhập `#383A40`, hover `#35373C`, chọn `#404249`, chữ `#F2F3F5`, chữ phụ `#B5BAC1`, chữ mờ `#949BA4`, nút chính `#5865F2`, lỗi/huy hiệu `#F23F43`. Font Segoe UI; tiêu đề Segoe UI Semibold.

**Icon**: thay toàn bộ ảnh icon (đen trên nền trắng ngà) bằng glyph font **Segoe MDL2 Assets** (có sẵn Win10/11), màu `#B5BAC1`, rê chuột sáng `#F2F3F5` trên nền hover. Áp cho: thanh điều hướng trái (avatar/thông tin tài khoản, tin nhắn, bạn bè, cài đặt, đăng xuất), tìm kiếm, thêm bạn (+), 3 nút header (gọi, video, sao chép), gửi, đính kèm (+ tròn).

**Bố cục cửa sổ chính** (co giãn, kích thước tối thiểu ~940×600): thanh điều hướng 72px bên trái · cột cuộc trò chuyện ~300px · khung chat chiếm phần còn lại (header tên người đang chat trên cùng, ô nhập dưới cùng).

**Danh sách cuộc trò chuyện** — mỗi dòng ~64px: avatar tròn 40px chữ cái đầu (màu nền chọn ổn định theo email), tên, giờ góc phải (`HH:mm` nếu hôm nay, `Hôm qua`, hoặc `dd/MM`), dòng preview một dòng cắt "…": tin của mình có tiền tố `Bạn: `, tin file `📎 <tên>` / `🖼 <tên>`, chưa có tin `Chưa có tin nhắn`. Chưa đọc: tên + preview chữ trắng đậm, huy hiệu đỏ bên phải với số (`99+` nếu lớn hơn). Ô tìm kiếm lọc theo username như hiện nay. Có tin mới → dòng đó nhảy lên đầu, preview/giờ/huy hiệu cập nhật ngay. Tin từ conversation chưa có trong danh sách (bạn mới) → tải lại danh sách.

**Khung chat**:
- Tin nhóm theo người gửi: đầu nhóm có avatar + **username** (tra từ danh sách bạn bè và hồ sơ của mình; không tìm thấy thì hiện email) + giờ mờ. Tin liên tiếp cùng người gửi cách nhau ≤ 5 phút gộp vào nhóm, không lặp đầu nhóm. Khoảng cách 16px giữa các nhóm, 2px giữa các tin trong nhóm. Dải ngăn ngày (`Hôm nay`, `Hôm qua`, `dd/MM/yyyy`) khi sang ngày khác.
- Chữ tự xuống dòng theo bề rộng khung, co giãn khi đổi kích thước cửa sổ.
- **Ảnh**: hiện trong chat, vừa khung tối đa 320×240 giữ tỉ lệ. Ảnh ≤ 10 MB tự tải (ngoài luồng UI, có ô chờ trong lúc tải); lớn hơn hiện ô "🖼 <tên> · <dung lượng> · Xem". Click ảnh → cửa sổ xem tài liệu. Ảnh đã tải giữ trong bộ nhớ suốt phiên.
- **Thẻ file**: icon theo loại (PDF đỏ, Word xanh, khác xám), tên cắt "…", dung lượng; nút **Xem** (chỉ `.pdf`, `.docx`), **Mở**, **Lưu**.
- **Đang gửi file**: thẻ file tạm hiện ngay trong chat với thanh tiến trình; xong thì được thay bằng tin thật server đẩy về; lỗi thì thẻ báo lỗi.
- Có tin mới: tự cuộn xuống nếu đang ở cuối; nếu đang kéo lên đọc thì giữ nguyên vị trí.
- Ô nhập: nền `#383A40`, placeholder `Nhắn tin cho @<username>`, nút + (đính kèm) bên trái, nút gửi bên phải, Enter để gửi.

**Cửa sổ xem tài liệu** (WebView2): thanh trên có tên file, **Lưu**, **Mở bằng ứng dụng khác**. PDF → trình xem PDF của WebView2. `.docx` → Mammoth chuyển HTML, bọc CSS trang sáng giữa nền tối, rộng tối đa ~816px. Ảnh → hiển thị vừa cửa sổ. Thiếu WebView2 Runtime hoặc chuyển đổi lỗi → thông báo trong cửa sổ + vẫn còn Lưu/Mở.

**Các form khác**: đăng nhập/đăng ký (`Start`), lời mời kết bạn, thông tin tài khoản dùng cùng bảng màu: ô nhập phẳng nền `#1E1F22`, nhãn chữ phụ, nút chính `#5865F2`, nút phụ xám.

## 9. Kiểm thử

- Server/giao thức: mở rộng `docs/e2e-file-test.ps1` — push tới session không mở phòng, định dạng `MSG`/`FILE` mới, `CONTACTS` có tin cuối + thứ tự + `UnreadCount` (tăng khi bên kia gửi, về 0 sau JOIN, giữ nguyên qua kết nối mới), `HISTORY` tối đa 100 tin + `SentAt`.
- Client: logic thuần (định dạng giờ `HH:mm`/`Hôm qua`/`dd/MM`, chuỗi preview, quy tắc gộp nhóm 5 phút, dải ngày, huy hiệu `99+`, phân tích dòng push) tách thành lớp tĩnh có unit test chạy **không cần server**; test cần server giữ riêng.
- Test tay: checklist trong `docs/HUONG-DAN-CHAY-THU.md` cập nhật (2 client trên một máy, xem PDF/Word/ảnh, chưa đọc qua lần tắt/mở app, co giãn cửa sổ, thiếu WebView2 thì không crash).

## 10. Quyết định nhỏ (call của người viết thiết kế — người dùng kiểm tra khi đọc)

- Mọi giờ hiển thị theo **giờ máy client** (server gửi UTC). Giờ trong dòng push phải là đúng `sent_at` đã lưu DB để khớp với `HISTORY`.
- Tin đến khi cuộc trò chuyện **đang mở** tính là đã đọc, kể cả khi cửa sổ đang thu nhỏ (giống quy tắc JOIN; không theo dõi focus cửa sổ).
- Badge chưa đọc có thể lớn hơn 100 trong khi khung chat chỉ tải 100 tin gần nhất — chấp nhận.

## 11. Để người thực hiện tự quyết

- Cấu trúc control (một control khung chat tự vẽ hay ghép nhiều control con), cách sắp xếp lại các control trong `Main.Designer.cs` (đặt `Dock` lúc chạy hay sửa Designer).
- Mã glyph cụ thể của Segoe MDL2 cho từng icon.
- Thư mục tạm cho file xem trước và thư mục dữ liệu WebView2 (phải ghi được, hai client cùng máy không xung đột; dọn khi thoát).
- Chi tiết khoảng đệm/bo góc ngoài các số đã ghi ở trên.
