// TỔNG QUAN CHỨC NĂNG MAIN FORM
// - Hiển thị danh sách bạn bè, nhóm và tìm kiếm cuộc trò chuyện.
// - Mở cuộc trò chuyện, tải lịch sử, gửi và nhận tin nhắn.
// - Gửi, xem trước, mở và lưu file đính kèm.
// - Điều khiển cuộc gọi thoại 1–1 và nhóm, cập nhật trạng thái cuộc gọi.
// - Mở lời mời kết bạn, thông tin tài khoản và đăng xuất.
// - Quản lý kết nối TCP và giải phóng tài nguyên khi đóng cửa sổ.
using ChatProtocol;
using SampleChatApp.Ui;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SampleChatApp
{
    public partial class Main : Form
    {
        private readonly Button callButton = new();
        private VoiceCallController? voiceCall;
        private VoiceCallForm? voiceCallForm;
        private readonly Start startmenu;
        private readonly string email_login;
        private readonly string password_login;
        private readonly ConversationList conversations = new();
        private readonly ConversationTabs conversationTabs = new();
        private int openVersion; // tăng mỗi lần mở cuộc trò chuyện; kết quả tải cũ về muộn thì bỏ qua
        private readonly object sendLock = new();

        private Socket? chatSocket;
        private StreamReader? chatReader;
        private StreamWriter? chatWriter;
        private volatile bool closing;
        private int? currentConversationId;
        private readonly ChatView chatView = new();
        private string myName = "";

        /// <summary>
        /// Khởi tạo cửa sổ chat, lưu thông tin đăng nhập và thiết lập các thành phần giao diện.
        /// </summary>
        public Main(Start startmenu, string email_login, string password_login)
        {
            InitializeComponent();
            this.startmenu = startmenu;
            this.email_login = email_login;
            this.password_login = password_login;
            clienttxtbox.KeyDown += clienttxtbox_KeyDown;
            timkiemtxtbox.KeyDown += timkiemtxtbox_KeyDown;
            FormClosed += Main_FormClosed;
            InitializeContactList();
            InitializeFileControls();
            InitializeVoiceCall();
            ApplyLayout();
        }

        private CredentialsPayload Creds => new() { Email = email_login, Password = password_login };

        /// <summary>
        /// Thiết lập khung chat và sự kiện xem, mở hoặc lưu file đính kèm.
        /// </summary>
        private void InitializeFileControls()
        {
            chatview.Visible = false; // ListView cũ trong Designer, thay bằng ChatView vẽ tay
            chatView.Dock = DockStyle.Fill;
            chatView.Creds = () => Creds;
            chatView.DisplayName = NameOf;
            chatView.FileActionRequested += async (file, action) => await HandleFileActionAsync(file, action);
            doanchatpanel.Controls.Add(chatView);
            chatView.BringToFront();
        }

        /// <summary>
        /// Khởi tạo bộ điều khiển cuộc gọi và đăng ký các sự kiện trạng thái, thông báo.
        /// </summary>
        private void InitializeVoiceCall()
        {
            voiceCall = new VoiceCallController(ServerApi.Host, SendServerCommand, NameOf);
            voiceCall.StateChanged += OnVoiceCallStateChanged;
            voiceCall.GroupAvailable += OnGroupCallAvailable;
            voiceCall.GroupCallsChanged += () => _ = LoadContactsAsync();
            voiceCall.Notice += msg =>
            {
                if (IsDisposed || Disposing) return;
                if (InvokeRequired && IsHandleCreated)
                    BeginInvoke(new Action(() => ShowVoiceNotice(msg)));
                else
                    ShowVoiceNotice(msg);
            };
        }

        /// <summary>
        /// Hiển thị thông báo liên quan đến cuộc gọi thoại.
        /// </summary>
        private void ShowVoiceNotice(string msg)
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show(this, msg, "Cuộc gọi thoại", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>
        /// Bắt đầu hoặc tham gia cuộc gọi thoại của cuộc trò chuyện đang chọn.
        /// </summary>
        private void StartVoiceCall()
        {
            if (chatWriter == null || chatSocket?.Connected != true)
            {
                MessageBox.Show(this, "Chưa kết nối được đến server.", "Cuộc gọi thoại",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (conversations.Selected is not ConversationItem contact)
            {
                MessageBox.Show(this, "Hãy chọn một người bạn để gọi thoại.", "Cuộc gọi thoại",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (contact.IsGroup && contact.ConversationId is int groupId)
                voiceCall?.StartGroupCall(groupId, contact.DisplayName);
            else if (!contact.IsGroup)
                voiceCall?.StartCall(contact.Email);
        }

        /// <summary>
        /// Đồng bộ cửa sổ cuộc gọi với trạng thái mới của bộ điều khiển trên luồng giao diện.
        /// </summary>
        private void OnVoiceCallStateChanged()
        {
            if (IsDisposed || Disposing || voiceCall == null) return;
            if (InvokeRequired)
            {
                if (IsHandleCreated)
                    BeginInvoke(new Action(OnVoiceCallStateChanged));
                return;
            }

            if (voiceCall.State == VoiceCallState.Idle)
            {
                voiceCallForm?.CloseFromController();
                voiceCallForm = null;
                return;
            }

            if (voiceCallForm == null || voiceCallForm.IsDisposed)
            {
                voiceCallForm = new VoiceCallForm(voiceCall);
                voiceCallForm.Show(this);
            }
            voiceCallForm.SyncUi();
            if (voiceCall.State == VoiceCallState.Incoming)
            {
                if (voiceCallForm.WindowState == FormWindowState.Minimized)
                    voiceCallForm.WindowState = FormWindowState.Normal;
                voiceCallForm.BringToFront();
                voiceCallForm.Activate();
            }
        }

        /// <summary>
        /// Chuyển email thành tên hiển thị của người dùng trong giao diện chat.
        /// </summary>
        private string NameOf(string email) =>
            email == email_login ? (myName.Length > 0 ? myName : "Bạn")
            : conversations.FindByEmail(email)?.DisplayName ?? conversations.FindMemberName(email) ?? email;

        /// <summary>
        /// Tải tên hiển thị của tài khoản đang đăng nhập từ server.
        /// </summary>
        private async Task LoadMyNameAsync()
        {
            try
            {
                CredentialsPayload creds = Creds;
                myName = await Task.Run(() =>
                    ServerApi.DecodeData<ProfileName>(ServerApi.Send("PROFILE", creds)).Username);
                if (!IsDisposed) chatView.Invalidate();
            }
            catch { /* không có tên thì hiện "Bạn" */ }
        }

        /// <summary>
        /// Mở hộp thoại chọn file, kiểm tra dung lượng và gửi file vào cuộc trò chuyện.
        /// </summary>
        private async Task AttachFileAsync()
        {
            if (currentConversationId is not int conversationId)
            {
                MessageBox.Show("Hãy chọn một tài khoản trước khi gửi file.");
                return;
            }

            using var dialog = new OpenFileDialog { Title = "Chọn file hoặc ảnh để gửi" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            long length = new FileInfo(dialog.FileName).Length;
            if (length == 0 || length > FileFraming.MaxFileSize)
            {
                MessageBox.Show("File phải lớn hơn 0 byte và không quá 50 MB.", "Gửi file",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string path = dialog.FileName;
            PendingUpload pending = chatView.AddPendingUpload(Path.GetFileName(path), length);
            // Progress<T> đưa cập nhật về luồng UI.
            var progress = new Progress<long>(pending.Report);
            string? error;
            try
            {
                string response = await Task.Run(() =>
                    ServerApi.UploadFile(Creds, conversationId, path, progress));
                // Thành công: server phát FILE|... về cho cả người gửi nên chỉ cần bỏ thẻ "đang gửi".
                error = response.StartsWith("OK|FILE|", StringComparison.Ordinal) ? null : response switch
                {
                    "ERR|DENIED" => "Không có quyền gửi file vào cuộc trò chuyện này.",
                    "ERR|INVALID_SIZE" => "File phải lớn hơn 0 byte và không quá 50 MB.",
                    "ERR|INVALID_CREDENTIALS" => "Phiên đăng nhập không hợp lệ. Hãy đăng nhập lại.",
                    _ => "Server không nhận file: " + response
                };
            }
            catch (Exception ex)
            {
                error = "Gửi file thất bại: " + ex.Message;
            }

            if (IsDisposed) return;
            if (error == null) pending.Remove();
            else if (currentConversationId == conversationId) pending.Fail(error);
            else MessageBox.Show(error, "Gửi file", MessageBoxButtons.OK, MessageBoxIcon.Warning); // đã chuyển sang chat khác, thẻ không còn
        }

        /// <summary>
        /// Xử lý yêu cầu xem trước, mở hoặc lưu file đính kèm.
        /// </summary>
        private async Task HandleFileActionAsync(ChatFile file, FileAction action)
        {
            try
            {
                if (action == FileAction.Save)
                {
                    using var dialog = new SaveFileDialog { FileName = file.Name, Title = "Lưu file" };
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    string path = dialog.FileName;
                    await Task.Run(() => DownloadTo(file, path));
                    return;
                }

                if (action == FileAction.View && ChatFormat.CanPreview(file.Name))
                {
                    DocumentViewer.Show(this, file, () => Task.Run(() => DownloadToTemp(file)),
                        a => _ = HandleFileActionAsync(file, a));
                    return;
                }

                string temp = await Task.Run(() => DownloadToTemp(file));
                Process.Start(new ProcessStartInfo(temp) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không tải được file: " + ex.Message, "Tải file",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Tải file từ server vào đường dẫn được chỉ định và xóa file tải dở khi lỗi.
        /// </summary>
        private void DownloadTo(ChatFile file, string path)
        {
            try
            {
                using var fs = File.Create(path);
                ServerApi.DownloadFile(Creds, file.FileId, fs);
            }
            catch
            {
                File.Delete(path); // không để lại file tải dở
                throw;
            }
        }


        /// <summary>
        /// Tải file vào thư mục tạm để xem trước hoặc mở bằng ứng dụng tương ứng.
        /// </summary>
        private string DownloadToTemp(ChatFile file)
        {
            string dir = Path.Combine(DocumentViewer.PreviewDir, file.FileId); // %TEMP%\ChatAppPreview\<pid>\<fileId>\<tên>
            string path = Path.Combine(dir, Path.GetFileName(file.Name));
            if (File.Exists(path)) return path;
            Directory.CreateDirectory(dir);
            DownloadTo(file, path);
            return path;
        }

        /// <summary>
        /// Thiết lập danh sách cuộc trò chuyện và các sự kiện chọn, tìm kiếm.
        /// </summary>
        private void InitializeContactList()
        {
            conversationTabs.Dock = DockStyle.Top;
            conversationTabs.SelectionChanged += (_, _) =>
            {
                conversations.ShowGroups = conversationTabs.GroupsSelected;
                timkiemtxtbox.PlaceholderText = conversationTabs.GroupsSelected ? "Tìm nhóm" : "Tìm bạn bè";
            };
            // Danh sách tự đổi tab (vd mở nhóm vừa tạo) thì tab trên cũng đổi theo.
            conversations.Changed += (_, _) =>
            {
                conversationTabs.GroupsSelected = conversations.ShowGroups;
                conversationTabs.SetUnread(conversations.UnreadIn(groups: false), conversations.UnreadIn(groups: true));
            };

            conversations.Dock = DockStyle.Fill;
            conversations.MyEmail = email_login;
            conversations.SelectedIndexChanged += async (_, _) => await OpenSelectedConversationAsync();
            timkiemtxtbox.TextChanged += (_, _) => conversations.ApplyFilter(timkiemtxtbox.Text);

            danhsachlienhe.Controls.Add(conversations);
            danhsachlienhe.Controls.Add(conversationTabs);
        }

        /// <summary>
        /// Kết nối socket chat và tải thông tin tài khoản, danh sách cuộc trò chuyện khi mở form.
        /// </summary>
        private async void Main_Load(object sender, EventArgs e)
        {
            ConnectToChatServer();
            if (chatSocket?.Connected != true)
                return;
            _ = LoadMyNameAsync();
            await LoadContactsAsync();
        }

        /// <summary>
        /// Tải danh sách bạn bè và nhóm chat từ server ngoài luồng giao diện.
        /// </summary>
        private async Task LoadContactsAsync()
        {
            try
            {
                CredentialsPayload creds = Creds;
                List<ConversationItem> items = await Task.Run(() =>
                    ServerApi.DecodeData<List<ConversationItem>>(ServerApi.Send("CONTACTS", creds)));
                if (IsDisposed) return;
                conversations.SetItems(items.Where(i => i.Email.Trim().Length > 0));
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show("Không tải được danh sách cuộc trò chuyện: " + ex.Message,
                        "Lỗi server", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Hiển thị hộp thoại chọn thành viên, gửi yêu cầu tạo nhóm và mở nhóm mới.
        /// </summary>
        private async Task CreateGroupAsync()
        {
            IReadOnlyList<ConversationItem> friends = conversations.Friends();
            if (friends.Count < CreateGroupDialog.MinFriends)
            {
                MessageBox.Show($"Cần ít nhất {CreateGroupDialog.MinFriends} người bạn để tạo nhóm.", "Tạo nhóm",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dialog = new CreateGroupDialog(friends);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            var payload = new GroupCreatePayload
            {
                Email = email_login,
                Password = password_login,
                Title = dialog.GroupTitle,
                MemberEmails = dialog.SelectedEmails
            };

            string response;
            try { response = await Task.Run(() => ServerApi.Send("GROUP_CREATE", payload)); }
            catch (Exception ex)
            {
                MessageBox.Show("Không tạo được nhóm: " + ex.Message, "Tạo nhóm",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (IsDisposed) return;

            if (!response.StartsWith("CONV|", StringComparison.Ordinal) ||
                !int.TryParse(response.AsSpan(5), out int conversationId))
            {
                string error = response switch
                {
                    "ERR|INVALID_INPUT" => "Tên nhóm không hợp lệ (1 đến 100 ký tự, không xuống dòng).",
                    "ERR|INVALID_MEMBER_COUNT" => "Nhóm cần từ 3 đến 50 người, tính cả bạn.",
                    "ERR|NOT_FRIENDS" => "Chỉ thêm được bạn bè đã chấp nhận vào nhóm.",
                    "ERR|INVALID_CREDENTIALS" => "Phiên đăng nhập không hợp lệ. Hãy đăng nhập lại.",
                    _ => "Server không tạo được nhóm: " + response
                };
                MessageBox.Show(error, "Tạo nhóm", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            await LoadContactsAsync();
            conversations.SelectConversation(conversationId); // mở luôn nhóm vừa tạo
        }
        /// <summary>
        /// Xử lý phím Enter trong ô tìm kiếm để lọc danh sách và tránh tiếng bíp.
        /// </summary>
        private void timkiemtxtbox_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                conversations.ApplyFilter(timkiemtxtbox.Text);
            }
        }

        /// <summary>
        /// Mở cuộc trò chuyện được chọn, tải lịch sử và gửi lệnh JOIN tới server.
        /// </summary>
        private async Task OpenSelectedConversationAsync()
        {
            if (conversations.Selected is not ConversationItem contact) return;
            int version = ++openVersion;
            tenlienhe.Text = contact.DisplayName;
            clienttxtbox.PlaceholderText = contact.IsGroup
                ? $"Nhắn tin vào nhóm {contact.DisplayName}"
                : $"Nhắn tin cho @{contact.DisplayName}";
            // Xóa ngay khung cũ; tin đẩy về trong lúc tải được tính là chưa đọc thay vì vẽ nhầm chỗ.
            currentConversationId = null;
            chatView.EmptyText = "Đang tải…";
            chatView.Clear();

            try
            {
                int? knownId = contact.ConversationId;
                var (conversationId, messages) = await Task.Run(() =>
                {
                    int id = knownId ?? GetOrCreateConversation(email_login, contact.Email);
                    return (id, FetchHistory(id));
                });
                if (version != openVersion || IsDisposed) return; // người dùng đã chọn người khác

                contact.ConversationId = conversationId;
                currentConversationId = conversationId;
                ShowHistory(messages);
                SendServerCommand($"JOIN|{conversationId}");
                conversations.MarkRead(conversationId);
            }
            catch (Exception ex)
            {
                if (version == openVersion && !IsDisposed)
                    MessageBox.Show("Không mở được cuộc trò chuyện: " + ex.Message,
                        "Lỗi server", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Tìm hoặc tạo cuộc trò chuyện 1–1 giữa hai tài khoản qua server.
        /// </summary>
        private int GetOrCreateConversation(string firstEmail, string secondEmail)
        {
            string response = ServerApi.Send("GETCONV", new ConversationPayload
            {
                Email = firstEmail,
                Password = password_login,
                OtherEmail = secondEmail
            });
            if (response.StartsWith("CONV|", StringComparison.Ordinal) &&
                int.TryParse(response.AsSpan(5), out int id))
                return id;
            throw new InvalidOperationException("Server không tạo được conversation: " + response);
        }

        /// <summary>
        /// Lấy lịch sử tin nhắn của cuộc trò chuyện theo ID từ server.
        /// </summary>
        private List<MessagePayload> FetchHistory(int conversationId)
        {
            string response = ServerApi.Send("HISTORY", new HistoryPayload
            {
                Email = email_login,
                Password = password_login,
                ConversationId = conversationId
            });
            return ServerApi.DecodeData<List<MessagePayload>>(response);
        }

        /// <summary>
        /// Hiển thị lịch sử văn bản và file đính kèm trong khung chat.
        /// </summary>
        private void ShowHistory(List<MessagePayload> messages)
        {
            chatView.Clear();
            chatView.EmptyText = "Chưa có tin nhắn. Hãy gửi lời chào!";
            foreach (MessagePayload m in messages)
            {
                DateTime utc = DateTime.SpecifyKind(m.SentAt, DateTimeKind.Utc);
                if (m.FileId != null)
                    chatView.AddFile(m.SenderEmail, utc, new ChatFile(m.FileId, m.MessageText, m.FileSize));
                else
                    chatView.AddMessage(m.SenderEmail, utc, m.MessageText);
            }
            chatView.Invalidate();
        }

        /// <summary>
        /// Mở kết nối TCP, xác thực tài khoản và khởi chạy luồng nhận dữ liệu.
        /// </summary>
        private void ConnectToChatServer()
        {
            try
            {
                var socket = new Socket(AddressFamily.InterNetwork,
                    SocketType.Stream, ProtocolType.Tcp);
                socket.Connect(ServerApi.Host, ServerApi.Port);
                chatSocket = socket;
                Stream stream = ServerApi.Secure(new NetworkStream(socket, ownsSocket: false));
                chatReader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
                chatWriter = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                SendServerCommand("AUTH|" + ServerApi.EncodePayload(new CredentialsPayload
                {
                    Email = email_login,
                    Password = password_login
                }));
                if (chatReader.ReadLine() != "OK|AUTH")
                    throw new InvalidOperationException("Server từ chối đăng nhập socket.");
                new Thread(ReceiveMessages) { IsBackground = true }.Start();
            }
            catch
            {
                MessageBox.Show("Không kết nối được đến server chat. Hãy mở server trước.",
                    "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Gửi một lệnh tới server qua socket với khóa để tránh ghi đồng thời.
        /// </summary>
        private void SendServerCommand(string command)
        {
            lock (sendLock)
                (chatWriter ?? throw new InvalidOperationException("Chưa kết nối server.")).WriteLine(command);
        }

        /// <summary>
        /// Gọi hàm gửi tin khi người dùng bấm nút gửi.
        /// </summary>
        private void sendbtn_Click(object? sender, EventArgs e) => SendMessage();

        /// <summary>
        /// Gửi tin khi người dùng nhấn Enter trong ô nhập.
        /// </summary>
        private void clienttxtbox_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SendMessage();
            }
        }

        /// <summary>
        /// Kiểm tra nội dung và cuộc trò chuyện đang mở rồi gửi tin tới server.
        /// </summary>
        private void SendMessage()
        {
            string message = clienttxtbox.Text.Trim();
            if (message.Length == 0) return;
            if (currentConversationId == null)
            {
                MessageBox.Show("Hãy chọn một tài khoản trước khi gửi tin.");
                return;
            }
            if (chatWriter == null || chatSocket?.Connected != true)
            {
                MessageBox.Show("Chưa kết nối được đến server.");
                return;
            }
            try
            {
                SendServerCommand($"MSG|{message}");
                clienttxtbox.Clear();
            }
            catch
            {
                MessageBox.Show("Mất kết nối với server.", "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Đọc sự kiện từ socket và chuyển việc cập nhật giao diện về luồng UI.
        /// </summary>
        private void ReceiveMessages()
        {
            try
            {
                while (!closing && chatReader != null)
                {
                    string? line = chatReader.ReadLine();
                    if (line == null) break;
                    if (line.StartsWith("CALL_", StringComparison.Ordinal))
                    {
                        if (!IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(() => voiceCall?.HandleServerLine(line)));
                    }
                    else if (line.StartsWith("SCREEN_", StringComparison.Ordinal))
                    {
                        if (line.StartsWith("SCREEN_ON|", StringComparison.Ordinal) && !IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(() => OnScreenShareStarted(line)));
                    }
                    else if (line.StartsWith("GROUP_UPDATED|", StringComparison.Ordinal))
                    {
                        if (!IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(() => _ = LoadContactsAsync()));
                    }
                    else if (ChatFormat.ParsePush(line) is PushMessage push)
                    {
                        if (!IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(() => OnPush(push)));
                    }
                    else if (line == "DENIED")
                    {
                        if (!IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(() =>
                                MessageBox.Show("Server từ chối tài khoản hoặc conversation này.")));
                        break;
                    }
                }
            }
            catch { /* Kết nối có thể bị đóng */ }
            finally
            {
                lock (sendLock)
                {
                    try { chatSocket?.Close(); } catch { }
                    chatSocket = null;
                    chatWriter = null;
                }
                if (!closing && !IsDisposed && IsHandleCreated)
                    BeginInvoke(new Action(() => voiceCall?.ConnectionLost()));
            }
        }

        /// <summary>
        /// Cập nhật danh sách và khung chat khi nhận tin nhắn từ server.
        /// </summary>
        private void OnPush(PushMessage push)
        {
            bool isOpen = currentConversationId == push.ConversationId;
            if (!conversations.ApplyPush(push, isOpen))
                _ = LoadContactsAsync(); // conversation mới (vừa kết bạn) chưa có trong danh sách
            if (!isOpen) return;

            if (push.FileId != null)
                chatView.AddFile(push.SenderEmail, push.SentAtUtc, new ChatFile(push.FileId, push.Text, push.FileSize));
            else
                chatView.AddMessage(push.SenderEmail, push.SentAtUtc, push.Text);
        }

        /// <summary>
        /// Dừng cuộc gọi và giải phóng socket, luồng đọc ghi khi đóng cửa sổ.
        /// </summary>
        private void Main_FormClosed(object? sender, FormClosedEventArgs e)
        {
            closing = true;
            StopScreenShare();
            voiceCall?.Dispose();
            try { chatSocket?.Shutdown(SocketShutdown.Both); } catch { }
            try { chatReader?.Dispose(); } catch { }
            try { chatWriter?.Dispose(); } catch { }
            try { chatSocket?.Close(); } catch { }
            chatSocket = null;
        }

        /// <summary>
        /// Đóng cửa sổ chat và hiển thị lại màn hình đăng nhập.
        /// </summary>
        private void logout()
        {
            Close();
            startmenu.Show();
        }

        /// <summary>
        /// Xử lý thao tác bấm biểu tượng đăng xuất.
        /// </summary>
        private void logoutpic_Click(object sender, EventArgs e) => logout();

        /// <summary>
        /// Mở cửa sổ thông tin tài khoản đang đăng nhập.
        /// </summary>
        private void avatarpic_Click(object sender, EventArgs e)
        {
            using var thongtin = new Thongtintaikhoan(email_login, password_login);
            thongtin.ShowDialog();
        }

        private sealed class ConversationPayload : CredentialsPayload
        {
            public string OtherEmail { get; set; } = "";
        }

        private sealed class HistoryPayload : CredentialsPayload
        {
            public int ConversationId { get; set; }
        }

        private sealed class ProfileName
        {
            public string Username { get; set; } = "";
        }

        private sealed class MessagePayload
        {
            /// <summary>
            /// Khởi tạo đối tượng dữ liệu dùng khi nhận lịch sử tin nhắn.
            /// </summary>
            public MessagePayload() { }
            public string SenderEmail { get; set; } = "";
            public string MessageText { get; set; } = "";
            public string? FileId { get; set; }
            public long FileSize { get; set; }
            public DateTime SentAt { get; set; }
        }

        private void chatpanel_Paint(object sender, PaintEventArgs e) { }

        private void userControl11_Load(object sender, EventArgs e) { }

        /// <summary>
        /// Mở cửa sổ lời mời kết bạn và tải lại danh sách sau khi đóng.
        /// </summary>
        private async void pictureBox4_Click(object sender, EventArgs e)
        {
            using (var requestForm = new friendrequests(email_login, password_login))
                requestForm.ShowDialog(this);

            // Sau khi chấp nhận lời mời, tải lại để người bạn mới xuất hiện ngay.
            await LoadContactsAsync();
        }

        private void callbtn_Click(object sender, EventArgs e)
        {
        }
    }
}






