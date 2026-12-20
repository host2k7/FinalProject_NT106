# Gửi file và ảnh — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gửi/nhận file và ảnh trong chat 1–1 qua kết nối TCP ngắn riêng (header + byte thô).

**Architecture:** Thêm 2 lệnh `FILE_UP`/`FILE_GET` vào server hiện có (cổng 9999). Dòng đầu của mọi kết nối được đọc từng byte bằng helper dùng chung `FileFraming` (link vào cả Server và SampleChatApp). File lưu đĩa ở `uploads/`, metadata ở bảng `ConversationFiles`.

**Tech Stack:** .NET 10 WinForms, Microsoft.Data.SqlClient, SQL LocalDB, xUnit cho test.

**Spec:** `docs/superpowers/specs/2026-12-19-file-transfer-design.md`

## Global Constraints
- Giới hạn file: `50 * 1024 * 1024` byte; file rỗng bị từ chối (`ERR|INVALID_SIZE`).
- fileId = `Guid.NewGuid().ToString("N")`; tên gốc chỉ lưu trong DB, qua `Path.GetFileName`.
- Env: `CHATAPP_SQL_CONNECTION` (mặc định `Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=ChatApp;Integrated Security=True;Trust Server Certificate=True`), `CHATAPP_HOST` (mặc định `127.0.0.1`).
- Không đổi định dạng các lệnh cũ.

## Review Focus
- Client ngắt giữa chừng khi upload → không còn file tạm, không có dòng DB (test: `CopyExactly` ném `EndOfStreamException` khi thiếu byte; server xóa `.part` trong `finally`).
- Tên file chứa đường dẫn `..\..\evil.exe` → lưu theo GUID, tên hiển thị chỉ `evil.exe`.
- Người không thuộc conversation gọi `FILE_GET` → `ERR|DENIED`, không gửi byte nào.
- Header dài bất thường (không có `\n`) → `ReadHeaderLine` ném `InvalidDataException` sau 64 KB (test).
- Upload khi người nhận không mở cuộc trò chuyện → vẫn thấy file trong lịch sử khi mở lại.

---

### Task 1: Helper đóng/mở khung `FileFraming` + test

**Files:**
- Create: `Server/FileFraming.cs`
- Create: `Server.Tests/Server.Tests.csproj`, `Server.Tests/FileFramingTests.cs`

**Interfaces:**
- Produces (namespace `ChatProtocol`, `public static class FileFraming`):
  - `const long MaxFileSize = 50L * 1024 * 1024;`
  - `string? ReadHeaderLine(Stream s, int maxBytes = 64 * 1024)` — đọc từng byte tới `\n`, bỏ `\r`, UTF-8; `null` nếu EOF trước byte đầu; EOF giữa dòng → trả phần đã đọc; vượt `maxBytes` → `InvalidDataException`.
  - `void CopyExactly(Stream src, Stream dst, long count, Action<long>? progress = null)` — buffer 64 KB, gọi `progress(totalCopied)` sau mỗi khối; thiếu byte → `EndOfStreamException`.
  - `bool IsImage(string fileName)` — đuôi `.png .jpg .jpeg .gif .bmp` (không phân biệt hoa thường).

- [ ] **Step 1: Test** (`net10.0-windows`, xUnit, ProjectReference tới `..\Server\Server.csproj`):
  - `ReadHeaderLine_StopsAtNewline_LeavesRestUnread`: stream `"FILE_UP|abc\r\nXYZ"` → `"FILE_UP|abc"`, byte tiếp theo đọc được là `'X'`.
  - `ReadHeaderLine_EmptyStream_ReturnsNull`.
  - `ReadHeaderLine_TooLong_Throws`: 70 000 byte `'a'` → `InvalidDataException`.
  - `CopyExactly_CopiesCountAndReportsProgress`: 200 000 byte nguồn, count 150 000 → đích 150 000 byte, progress cuối = 150 000.
  - `CopyExactly_ShortSource_Throws`: nguồn 10 byte, count 20 → `EndOfStreamException`.
  - `IsImage_ByExtension`: `"a.PNG"` true, `"a.pdf"` false.
- [ ] **Step 2:** `dotnet test Server.Tests` → FAIL (không biên dịch được).
- [ ] **Step 3:** Viết `FileFraming.cs`.
- [ ] **Step 4:** `dotnet test Server.Tests` → 6 passed.
- [ ] **Step 5:** Commit.

### Task 2: Server — config, bảng, FILE_UP / FILE_GET, lịch sử

**Files:** Modify `Server/Server.cs`

**Interfaces:**
- Consumes: `FileFraming.*`.
- Produces (giao thức, client Task 3 dùng):
  - `FILE_UP|b64json{Email,Password,ConversationId,FileName,Size}` → `READY` | `ERR|INVALID_CREDENTIALS|DENIED|INVALID_SIZE` ; sau byte → `OK|FILE|<fileId>`; broadcast `FILE|<sender>|<fileId>|<size>|<name>`.
  - `FILE_GET|b64json{Email,Password,FileId}` → `OK|<size>` + bytes | `ERR|DENIED|NOT_FOUND`.
  - `HISTORY` item thêm `FileId` (string?, null cho tin chữ), `FileSize` (long). Tin file: `MessageText` = tên file.

- [ ] **Step 1:** `DbConnectionString` = env `CHATAPP_SQL_CONNECTION` hoặc mặc định (Global Constraints). `EnsureChatTables` thêm (IF NOT EXISTS): `TaiKhoan(UserId INT IDENTITY PK, hovaten, email UNIQUE, PasswordHash NVARCHAR(256), username, nametag, UNIQUE(username,nametag))` (NVARCHAR(320)); `ConversationFiles(file_id NVARCHAR(32) PK, conversation_id INT FK, sender_email, file_name NVARCHAR(260), file_size BIGINT, uploaded_at DATETIME2 default)`; cột `ConversationMessages.file_id NVARCHAR(32) NULL` (`IF COL_LENGTH(...) IS NULL ALTER TABLE ADD`).
- [ ] **Step 2:** `HandleClient`: đọc dòng đầu bằng `FileFraming.ReadHeaderLine(stream)` trước khi tạo `StreamReader`; `FILE_UP` → `HandleFileUpload(stream, writer, payload)`, `FILE_GET` → `HandleFileDownload(stream, writer, payload)`.
- [ ] **Step 3:** `HandleFileUpload`: xác thực + `CanJoinConversation` + `0 < Size <= MaxFileSize` → `READY`; ghi `uploads/<id>.part` bằng `CopyExactly`, đổi tên thành `uploads/<id>`; một transaction insert `ConversationFiles` + `ConversationMessages(message_text=name, file_id=id)` + cập nhật `Conversations.messages = "[File] " + name`; trả `OK|FILE|id`; log; broadcast. `finally` xóa `.part` nếu còn.
- [ ] **Step 4:** `HandleFileDownload`: tra `ConversationFiles` → `CanJoinConversation(conversation_id, email)`; `OK|size` rồi copy file ra stream (flush writer trước khi ghi byte thô).
- [ ] **Step 5:** `GetConversationMessages` LEFT JOIN `ConversationFiles`, điền `FileId`/`FileSize`.
- [ ] **Step 6:** `dotnet build Server` → 0 error. Commit.

### Task 3: Client — nút 📎, tiến trình, hiển thị, tải về/xem ảnh

**Files:** Modify `SampleChatApp/SampleChatApp/Main.cs`, `Start.cs` (Host), `SampleChatApp.csproj` (link `..\..\Server\FileFraming.cs`).

**Interfaces:**
- Consumes: giao thức Task 2; `FileFraming.*`.
- Produces: `ServerApi.UploadFile(CredentialsPayload creds, int conversationId, string path, IProgress<long>? progress) : string` (trả dòng cuối server), `ServerApi.DownloadFile(CredentialsPayload creds, string fileId, Stream dst) : long`.

- [ ] **Step 1:** `ServerApi.Host` = env `CHATAPP_HOST` hoặc `127.0.0.1` (`static readonly`).
- [ ] **Step 2:** `UploadFile`/`DownloadFile` trên `TcpClient` riêng, đọc phản hồi bằng `ReadHeaderLine` (không dùng StreamReader), lỗi `ERR|x` → `InvalidOperationException(x)`.
- [ ] **Step 3:** `Main`: tạo trong code nút `📎` cạnh `sendbtn` và `ProgressBar` ẩn; chọn file bằng `OpenFileDialog`, kiểm tra kích thước phía client, upload trong `Task.Run`, khóa nút khi đang gửi.
- [ ] **Step 4:** Tin file = `ListViewItem` text `"{sender}: 📎|🖼 {name} ({size})"`, `Tag = ChatFile(fileId,name,size)`. Dùng cho cả `ReceiveMessages` (`FILE|...` split 5) và lịch sử.
- [ ] **Step 5:** `chatview.DoubleClick`: ảnh → tải vào `MemoryStream`, mở form xem trước (PictureBox Zoom + nút "Lưu…"); khác → `SaveFileDialog` rồi tải.
- [ ] **Step 6:** `dotnet build SampleChatApp` → 0 error. Commit.

### Task 4: Hướng dẫn chạy và test tay

**Files:** Create `docs/HUONG-DAN-CHAY-THU.md`

- [ ] **Step 1:** Các bước: `sqllocaldb start MSSQLLocalDB`, tạo DB `ChatApp`, chạy server, chạy 2 client, đăng ký 2 tài khoản, kết bạn, gửi file. Checklist test tay theo Review Focus + spec.
- [ ] **Step 2:** Chạy thật theo hướng dẫn tới mức tự động hóa được (server khởi động, tạo bảng, upload/download qua script). Commit.
