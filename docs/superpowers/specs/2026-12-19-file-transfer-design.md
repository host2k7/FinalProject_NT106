# Gửi file và ảnh trong chat 1–1 — thiết kế ngắn

**Mục đích:** người dùng gửi được file/ảnh cho bạn bè trong cuộc trò chuyện đang mở; chỉ cần chạy được để demo (không cần trình bày khung nhị phân trong báo cáo).

## Approaches
- A. Nhét file Base64 vào dòng lệnh hiện có — ít code nhất, nhưng +33% dung lượng, giới hạn ~10 MB.
- **B. Kết nối TCP riêng cho mỗi lần upload/download: một dòng header (có kích thước) rồi byte thô. — ĐÃ CHỌN.** Gửi file lớn, có thanh tiến trình, không đụng kênh chat realtime.
- C. Cổng riêng cho file — bỏ, vì phải mở thêm cổng firewall trên VM mà không được gì hơn B.

## Giao thức (cùng cổng 9999, kết nối ngắn)
- Upload: client `FILE_UP|b64json{Email,Password,ConversationId,FileName,Size}\n` → server `READY\n` hoặc `ERR|...\n` → client gửi đúng `Size` byte → server `OK|FILE|<fileId>\n`, rồi phát `FILE|<sender>|<fileId>|<size>|<name>` cho phòng.
- Download: client `FILE_GET|b64json{Email,Password,FileId}\n` → server `OK|<size>\n` + byte thô, hoặc `ERR|...\n`.
- Dòng header đọc từng byte trực tiếp từ NetworkStream (không qua StreamReader, vì StreamReader đọc lố vào phần byte thô).

## Quy tắc
- Giới hạn 50 MB, file rỗng bị từ chối. Chỉ thành viên của conversation (và đang là bạn bè) được upload/download.
- Server lưu ở `uploads/<fileId>` (fileId = GUID, không dùng tên gốc làm đường dẫn). Ghi ra file tạm, đủ byte mới đổi tên → không để lại file dở.
- DB: bảng mới `ConversationFiles`; `ConversationMessages` thêm cột `file_id` (nullable). Lịch sử trả kèm thông tin file.
- Server tự tạo `TaiKhoan` nếu chưa có (để chạy LocalDB không cần import bacpac). Connection string đọc từ biến môi trường `CHATAPP_SQL_CONNECTION`, mặc định LocalDB; client đọc `CHATAPP_HOST`, mặc định `127.0.0.1`.

## Giao diện
- Nút 📎 cạnh nút gửi + thanh tiến trình khi upload.
- Tin file: `alice: 📎 baocao.pdf (1.2 MB)`; ảnh: `🖼`. Double-click: ảnh → cửa sổ xem trước (có nút lưu); file khác → hộp "Save as".
- Ghi chú (call của builder): không vẽ thumbnail trong khung chat vì ListView dạng List phải có mọi dòng cùng chiều cao; thay bằng cửa sổ xem trước.

## Test
- Unit test cho hàm đọc dòng header / đọc đủ N byte (project `Server.Tests`).
- Checklist test tay: 2 client, file thường, ảnh, file rỗng, file > 50 MB, lịch sử sau khi mở lại, người ngoài tải file.
