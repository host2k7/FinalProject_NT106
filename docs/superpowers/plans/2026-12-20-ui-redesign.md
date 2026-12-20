# Làm lại giao diện + xem trước file + chưa đọc — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Khung chat/danh sách kiểu Discord-Messenger với ảnh inline, xem PDF/.docx trong app, preview tin mới nhất và chưa đọc lưu DB, giao diện tối thống nhất.

**Architecture:** Server đẩy tin `MSG`/`FILE` (có convId + giờ) tới mọi session của hai người, lưu `ConversationReads`, `CONTACTS` trả tin cuối + số chưa đọc. Client: logic thuần trong `ChatFormat` (có unit test), `Theme` dùng chung, 3 control mới (`ConversationList`, `ChatView`, `DocumentViewer`); `Main.Designer.cs` giữ nguyên, bố cục/màu/icon đặt lại lúc chạy.

**Tech Stack:** .NET 10 WinForms, Microsoft.Data.SqlClient, Microsoft.Web.WebView2, Mammoth, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-20-ui-redesign-design.md`

## Global Constraints
- Bảng màu (hex chính xác, §8 spec): nav `#1E1F22`, list `#2B2D31`, chat `#313338`, input `#383A40`, hover `#35373C`, selected `#404249`, text `#F2F3F5`, muted `#B5BAC1`, faint `#949BA4`, accent `#5865F2`, danger/badge `#F23F43`.
- Icon: font `Segoe MDL2 Assets`, màu muted, hover text.
- Gộp nhóm: cùng người gửi và cách nhau ≤ 5 phút và cùng ngày (giờ local). Khoảng cách 16px giữa nhóm, 2px trong nhóm.
- Ảnh inline tối đa 320×240; tự tải nếu ≤ 10 MB. HISTORY tối đa 100 tin.
- Push: `MSG|<convId>|<sender>|<sentAtUtc "o">|<text>`, `FILE|<convId>|<sender>|<sentAtUtc>|<fileId>|<size>|<name>`.
- Mọi mạng/đĩa ngoài luồng UI. Không sửa `*.Designer.cs`.
- Thư viện mới chỉ: `Microsoft.Web.WebView2`, `Mammoth`.

## Review Focus
- Hai client cùng máy mở cửa sổ xem tài liệu cùng lúc → không lỗi khóa thư mục dữ liệu WebView2 (mỗi tiến trình thư mục riêng).
- Tin đến cho conversation chưa có trong danh sách (vừa kết bạn) → danh sách tải lại, không crash.
- Text chứa `|` trong push → hiển thị nguyên vẹn (test `ParsePush`).
- Máy thiếu WebView2 Runtime / `.docx` hỏng → thông báo trong cửa sổ, nút Lưu/Mở vẫn dùng được.
- Chuyển conversation khi ảnh đang tải dở → ảnh về sau không bị vẽ vào khung chat mới.

---

### Task 1: Server — đẩy tin tới mọi session, đã đọc, CONTACTS/HISTORY mở rộng

**Files:** Modify `Server/Server.cs`, `docs/e2e-file-test.ps1`, `SampleChatApp.Tests/ClientFileRoundTripTests.cs` (gắn `[Trait("Category","Server")]`).

**Interfaces — Produces:**
- Push lines như Global Constraints, gửi tới mọi `ChatSession` có `Email` là một trong hai thành viên. `sentAtUtc` = `sent_at` đọc lại từ DB (`OUTPUT inserted.message_id, inserted.sent_at`).
- `CONTACTS` item: `Username, Email, ConversationId:int?, LastText:string?, LastIsFile:bool, LastSenderEmail:string?, LastAt:DateTime?(UTC), UnreadCount:int`; sắp xếp `LastAt` giảm dần, null cuối theo username.
- `HISTORY` item: thêm `SentAt:DateTime` (UTC); 100 tin gần nhất, cũ→mới.
- Bảng `ConversationReads(conversation_id, user_email, last_read_message_id BIGINT, PK(conversation_id,user_email))`; mark read khi `JOIN` (= max id) và khi đẩy tin tới session đang ở đúng conversation.

- [ ] **Step 1: Mở rộng e2e (RED)** — thêm check: push `MSG`/`FILE` mới tới B **khi B chưa JOIN** (chỉ AUTH); text `a|b` nguyên vẹn; `CONTACTS` của B: `LastText`, `LastIsFile`, `UnreadCount` = số tin A gửi; sau khi B mở kết nối mới + `JOIN` → `UnreadCount` 0 qua lệnh `CONTACTS` mới; `CONTACTS` của A xếp conversation có tin lên trước bạn chưa nhắn; `HISTORY` có `SentAt`; gửi 105 tin → `HISTORY` trả 100, tin cuối là tin thứ 105.
- [ ] **Step 2:** Chạy e2e với server hiện tại → FAIL ở các check mới.
- [ ] **Step 3:** Cài đặt trong `Server.cs`.
- [ ] **Step 4:** e2e → TẤT CẢ PASS; `dotnet test SampleChatApp.Tests` (server đang chạy) → pass.
- [ ] **Step 5:** Commit.

### Task 2: `ChatFormat` — logic thuần + unit test

**Files:** Create `SampleChatApp/SampleChatApp/Ui/ChatFormat.cs`, `SampleChatApp.Tests/ChatFormatTests.cs`.

**Interfaces — Produces** (`internal static class ChatFormat`, namespace `SampleChatApp.Ui`):
- `record PushMessage(int ConversationId, string SenderEmail, DateTime SentAtUtc, string Text, string? FileId, long FileSize)` — với FILE: `Text` = tên file.
- `PushMessage? ParsePush(string line)`
- `string ListTime(DateTime utc, DateTime nowLocal)` → `HH:mm` | `Hôm qua` | `dd/MM`
- `string DayDivider(DateTime utc, DateTime nowLocal)` → `Hôm nay` | `Hôm qua` | `dd/MM/yyyy`
- `string Preview(string? lastText, bool isFile, string? lastSender, string myEmail)` → `Chưa có tin nhắn` | `Bạn: …` | `📎 name` / `🖼 name`
- `string Badge(int n)` → `""` | `"7"` | `"99+"`
- `bool StartsNewGroup(string? prevSender, DateTime? prevUtc, string sender, DateTime utc)`
- `string Size(long bytes)` (chuyển từ `Main.FormatSize`)
- `enum FileKind { Image, Pdf, Word, Other }`, `FileKind Kind(string name)` (`.docx` → Word; `.doc` → Other), `bool CanPreview(string name)` (Image/Pdf/Word)

- [ ] **Step 1: Test** (`[Trait("Category","Unit")]`): `ParsePush_Msg_KeepsPipesInText` (`MSG|5|a@x|2026-12-20T07:00:00.0000000Z|a|b` → conv 5, text `a|b`, kind UTC); `ParsePush_File`; `ParsePush_Garbage_ReturnsNull` (`MSG|x`, `OK|JOIN`); `ListTime_TodayYesterdayOlder` (now local 2026-12-20 10:00: hôm nay 08:05 → `08:05`, hôm qua → `Hôm qua`, 2026-12-01 → `01/12`); `DayDivider_*` tương tự; `Preview_Cases` (null → `Chưa có tin nhắn`; mine text → `Bạn: hi`; theirs file png → `🖼 a.png`; mine file pdf → `Bạn: 📎 b.pdf`); `Badge_Cases` (0,7,99,100 → `""`,`7`,`99`,`99+`); `StartsNewGroup_Cases` (prev null → true; same sender +4m59s → false; +5m01s → true; other sender → true; same sender qua nửa đêm local → true); `Kind_Cases` (`a.PDF` Pdf, `b.docx` Word, `c.doc` Other, `d.jpeg` Image).
- [ ] **Step 2:** `dotnet test SampleChatApp.Tests --filter Category=Unit` → FAIL (không biên dịch).
- [ ] **Step 3:** Cài `ChatFormat.cs`.
- [ ] **Step 4:** cùng lệnh → PASS.
- [ ] **Step 5:** Commit.

### Task 3: `Theme` + bố cục Main + icon + restyle mọi form

**Files:** Create `SampleChatApp/SampleChatApp/Ui/Theme.cs`; Modify `Main.cs`, `Start.cs`, `friendrequests.cs`, `Thongtintaikhoan.cs`.

**Interfaces — Produces** (`internal static class Theme`): hằng màu theo Global Constraints (`Nav, List, Chat, Input, Hover, Selected, Text, Muted, Faint, Accent, Danger`); `Font Body`, `Font Bold`, `Font Title`; glyph hằng `Glyph.*`; `Button IconButton(string glyph, string tooltip, int size = 40)`; `void StylePrimary(Button)`, `StyleSecondary(Button)`, `StyleInput(TextBox)`, `StyleForm(Form)` (đệ quy đặt màu label/panel/groupbox); `Color AvatarColor(string email)`; `void DrawAvatar(Graphics g, Rectangle r, string name, string email)`.

- [ ] **Step 1:** `Theme.cs`; trong `Main`: đặt lại `Dock` (nav 72px trái, `danhsachvatk` 300px trái, `chatpanel` Fill; header Top, ô nhập Bottom, `doanchatpanel` Fill), `MinimumSize` 940×600, ẩn các `PictureBox` và thay bằng `IconButton` gọi đúng handler cũ (`avatarpic_Click`, `logoutpic_Click`, `pictureBox4_Click`, tìm kiếm, gửi, đính kèm); 3 nút header giữ, không chức năng.
- [ ] **Step 2:** Restyle `Start`, `friendrequests`, `Thongtintaikhoan` bằng `Theme`.
- [ ] **Step 3:** `dotnet build SampleChatApp/SampleChatApp` → 0 error; chụp màn hình Start + Main (Task 7 script) và xem ảnh.
- [ ] **Step 4:** Commit.

### Task 4: `ConversationList` — preview, giờ, chưa đọc, realtime

**Files:** Create `SampleChatApp/SampleChatApp/Ui/ConversationList.cs`; Modify `Main.cs`.

**Interfaces:**
- Consumes: `ChatFormat.ListTime/Preview/Badge`, `Theme.DrawAvatar`, CONTACTS Task 1.
- Produces: `sealed class ConversationItem { string Username, Email; int? ConversationId; string? LastText; bool LastIsFile; string? LastSenderEmail; DateTime? LastAt; int UnreadCount; }`; `class ConversationList : ListBox` (owner-draw 64px) với `void SetItems(IEnumerable<ConversationItem>)`, `void ApplyFilter(string username)`, `ConversationItem? Selected`, `bool ApplyPush(PushMessage p, bool isOpen)` (cập nhật item theo convId, tăng unread nếu `!isOpen` và không phải tin của mình, đưa lên đầu; trả false nếu không có convId đó), `void MarkRead(int convId)`, `string MyEmail { set; }`.

- [ ] **Step 1:** Cài `ConversationList`, thay `contactListBox` trong `Main`; `ReceiveMessages` dùng `ChatFormat.ParsePush` → `ApplyPush`; trả false → `LoadContacts()`.
- [ ] **Step 2:** Build; chạy server + 2 client, gửi tin khi bên kia đang mở conversation khác → badge tăng, mở ra → mất; tắt/mở app → badge còn. Chụp màn hình.
- [ ] **Step 3:** Commit.

### Task 5: `ChatView` — nhóm tin, ảnh inline, thẻ file, thẻ đang gửi

**Files:** Create `SampleChatApp/SampleChatApp/Ui/ChatView.cs`; Modify `Main.cs`.

**Interfaces:**
- Consumes: `ChatFormat.*`, `Theme.*`, `ServerApi.DownloadFile`.
- Produces: `class ChatView : UserControl` với `Func<string,string> DisplayName { set; }`, `Func<CredentialsPayload> Creds { set; }`, `event Action<ChatFile,FileAction> FileActionRequested` (`enum FileAction { View, Open, Save }`), `void Clear()`, `void AddMessage(string senderEmail, DateTime sentAtUtc, string text)`, `void AddFile(string senderEmail, DateTime sentAtUtc, ChatFile file)`, `PendingUpload AddPendingUpload(string fileName, long size)` (`PendingUpload.Report(long)`, `.Fail(string)`, `.Remove()`), `void ScrollToBottomIfPinned()`. `record ChatFile(string FileId, string Name, long Size)` chuyển từ `Main` sang `SampleChatApp.Ui`.

- [ ] **Step 1:** Cài `ChatView` (bỏ `chatview` ListView khỏi luồng dùng, `Visible=false`): nhóm 5 phút, dải ngày, khoảng cách 16/2px, wrap theo bề rộng, ảnh ≤10MB tự tải + cache theo fileId trong phiên, bỏ qua kết quả tải nếu `Clear()` đã gọi sau khi bắt đầu tải (đếm phiên), giữ cuộn nếu không ở cuối.
- [ ] **Step 2:** `Main` dùng `ChatView` cho HISTORY (SentAt) và push; upload hiện `PendingUpload`; double-buffer để cuộn mượt.
- [ ] **Step 3:** Build; 2 client: chữ dài, nhiều tin liên tiếp, ảnh nhỏ/lớn, PDF, đổi cỡ cửa sổ. Chụp màn hình.
- [ ] **Step 4:** Commit.

### Task 6: `DocumentViewer` — PDF/.docx/ảnh trong app

**Files:** Create `SampleChatApp/SampleChatApp/Ui/DocumentViewer.cs`; Modify `SampleChatApp.csproj` (PackageReference `Microsoft.Web.WebView2`, `Mammoth`), `Main.cs`.

**Interfaces:** Produces `static void DocumentViewer.Show(IWin32Window owner, ChatFile file, Func<Stream,Task> download)`; `Main` xử lý `FileActionRequested`: View → viewer, Open → tải vào temp + `Process.Start(UseShellExecute)`, Save → `SaveFileDialog` (xóa file dở khi lỗi).

- [ ] **Step 1:** Viewer: tải vào `%TEMP%\ChatAppPreview\<pid>\<fileId><ext>`; PDF/ảnh → navigate file URI; `.docx` → Mammoth `ConvertToHtml` → bọc CSS → ghi `.html` → navigate. WebView2 user data `%LOCALAPPDATA%\ChatApp\WebView2\<pid>`. Lỗi khởi tạo/chuyển đổi → label lỗi trong cửa sổ. Thanh trên: tên, Lưu, Mở bằng ứng dụng khác. Xóa thư mục `<pid>` khi app thoát.
- [ ] **Step 2:** Build; xem PDF, .docx, ảnh trên 2 client cùng lúc. Chụp màn hình.
- [ ] **Step 3:** Commit.

### Task 7: Tài liệu + kiểm chứng toàn bộ

**Files:** Modify `docs/HUONG-DAN-CHAY-THU.md`; Create `docs/ui-screenshot.ps1` (UI Automation: đăng nhập theo tham số, đóng MessageBox, chụp cửa sổ ra PNG).

- [ ] **Step 1:** Cập nhật hướng dẫn: lệnh test unit (`--filter Category=Unit`) / server; checklist mới (preview, chưa đọc qua tắt/mở, xem PDF/Word, co giãn, 2 client).
- [ ] **Step 2:** Chạy toàn bộ: unit, client-server tests, e2e, chụp màn hình Start/Main. Commit.
