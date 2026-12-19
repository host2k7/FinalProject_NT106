using System;
using System.Collections.Generic;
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
        private readonly Start startmenu;
        private readonly string email_login;
        private readonly string password_login;
        private readonly ListBox contactListBox = new();
        private readonly List<ContactItem> allContacts = new();
        private readonly Label contactHeader = new();
        private readonly object sendLock = new();

        private Socket? chatSocket;
        private StreamReader? chatReader;
        private StreamWriter? chatWriter;
        private volatile bool closing;
        private int? currentConversationId;

        // Khởi tạo form và cấu hình các sự kiện giao diện.
        public Main(Start startmenu, string email_login, string password_login)
        {
            InitializeComponent();
            ApplyDiscordTheme();
            this.startmenu = startmenu;
            this.email_login = email_login;
            this.password_login = password_login;
            clienttxtbox.KeyDown += clienttxtbox_KeyDown;
            // Tìm kiếm bằng nút kính lúp hoặc phím Enter.
            timkiemicon.Click += timkiemicon_Click;
            timkiemtxtbox.KeyDown += timkiemtxtbox_KeyDown;
            timkiemtxtbox.PlaceholderText = "Tìm theo username...";
            FormClosed += Main_FormClosed;
            chatview.View = View.List;
            InitializeContactList();
        }

        // Áp dụng bảng màu tối và kiểu nút lấy cảm hứng từ Discord.
        private void ApplyDiscordTheme()
        {

            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);

            navi_panel.BorderStyle = BorderStyle.None;

            tenlienhe.Text = "Chọn cuộc trò chuyện";
            tenlienhe.Font = new Font("Segoe UI Semibold", 14F, FontStyle.Bold);

            clienttxtbox.BorderStyle = BorderStyle.FixedSingle;
            clienttxtbox.Font = new Font("Segoe UI", 11F);
            clienttxtbox.PlaceholderText = "Nhắn tin...";
            clienttxtbox.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;

            foreach (Control control in navi_panel.Controls)
            {
                if (control is PictureBox picture)
                {
                    picture.BorderStyle = BorderStyle.None;
                }
            }
        }

        // Vẽ từng liên hệ và làm nổi bật liên hệ đang chọn.
        private void contactListBox_DrawItem(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= contactListBox.Items.Count)
                return;

            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color rowColor = selected
                ? Color.FromArgb(64, 66, 72)
                : Color.FromArgb(43, 45, 49);
            Color textColor = selected
                ? Color.FromArgb(255, 255, 255)
                : Color.FromArgb(219, 222, 225);

            using (var brush = new SolidBrush(rowColor))
                e.Graphics.FillRectangle(brush, e.Bounds);

            string text = contactListBox.Items[e.Index]?.ToString() ?? "";
            Rectangle textBounds = Rectangle.Inflate(e.Bounds, -14, 0);
            TextRenderer.DrawText(
                e.Graphics, text, e.Font ?? contactListBox.Font, textBounds, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            if ((e.State & DrawItemState.Focus) == DrawItemState.Focus)
                e.DrawFocusRectangle();
        }
        // Tạo danh sách liên hệ trong panel.
        private void InitializeContactList()
        {
            contactHeader.Text = "TIN NHẮN TRỰC TIẾP";
            contactHeader.Dock = DockStyle.Top;
            contactHeader.Height = 42;
            contactHeader.Padding = new Padding(14, 0, 0, 0);
            contactHeader.TextAlign = ContentAlignment.MiddleLeft;
            contactHeader.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);

            contactListBox.Dock = DockStyle.Fill;
            contactListBox.BorderStyle = BorderStyle.None;
            contactListBox.IntegralHeight = false;
            contactListBox.Font = new Font("Segoe UI", 10F);
            contactListBox.DrawMode = DrawMode.OwnerDrawFixed;
            contactListBox.ItemHeight = 40;
            contactListBox.DrawItem += contactListBox_DrawItem;
            contactListBox.SelectedIndexChanged += contactListBox_SelectedIndexChanged;

            danhsachlienhe.Controls.Add(contactListBox);
            danhsachlienhe.Controls.Add(contactHeader);
        }

        // Chuẩn bị database, tải liên hệ và kết nối server.
        private void Main_Load(object sender, EventArgs e)
        {
            ConnectToChatServer();
            if (chatSocket?.Connected != true)
                return;

            try
            {
                LoadContacts();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không tải được danh bạ từ database online: " + ex.Message,
                    "Lỗi server", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Tải username và email một lần để tìm kiếm trên danh sách liên hệ.
        private void LoadContacts()
        {
            string response = ServerApi.Send("CONTACTS", new CredentialsPayload
            {
                Email = email_login,
                Password = password_login
            });
            List<ContactPayload> contacts = ServerApi.DecodeData<List<ContactPayload>>(response);

            allContacts.Clear();
            foreach (ContactPayload contact in contacts)
            {
                string username = contact.Username.Trim();
                string email = contact.Email.Trim();
                if (email.Length == 0) continue;
                string displayName = string.IsNullOrWhiteSpace(username) ? email : username;
                allContacts.Add(new ContactItem(username, displayName, email));
            }

            RefreshContactList("");
        }

        // Hiển thị tất cả liên hệ hoặc chỉ username khớp từ khóa.
        private void RefreshContactList(string usernameFilter)
        {
            contactListBox.BeginUpdate();
            contactListBox.Items.Clear();
            contactListBox.Enabled = true;

            foreach (ContactItem contact in allContacts)
            {
                // So sánh không phân biệt chữ hoa và chữ thường.
                if (string.IsNullOrWhiteSpace(usernameFilter) ||
                    contact.Username.Contains(usernameFilter, StringComparison.OrdinalIgnoreCase))
                {
                    contactListBox.Items.Add(contact);
                }
            }

            if (contactListBox.Items.Count == 0)
            {
                contactListBox.Items.Add(allContacts.Count == 0
                    ? "Chưa có tài khoản khác."
                    : "Không tìm thấy username phù hợp.");
                contactListBox.Enabled = allContacts.Count > 0;
            }

            contactListBox.EndUpdate();
        }

        // Thực hiện tìm kiếm
        private void timkiemicon_Click(object? sender, EventArgs e)
        {
            RefreshContactList(timkiemtxtbox.Text.Trim());
        }

        // Cho phép nhấn Enter để tìm mà không cần bấm biểu tượng.
        private void timkiemtxtbox_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                RefreshContactList(timkiemtxtbox.Text.Trim());
            }
        }
        // Mở hoặc tạo cuộc trò chuyện với user được chọn.
        private void contactListBox_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (contactListBox.SelectedItem is not ContactItem contact ||
                string.Equals(contact.Email, email_login, StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                currentConversationId = GetOrCreateConversation(email_login, contact.Email);
                tenlienhe.Text = contact.DisplayName;
                LoadConversationMessages(currentConversationId.Value);
                SendServerCommand($"JOIN|{currentConversationId.Value}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không mở được cuộc trò chuyện: " + ex.Message,
                    "Lỗi database", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Tìm conversation của hai email hoặc tạo mới.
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

        // Tải lịch sử tin nhắn của conversation.
        private void LoadConversationMessages(int conversationId)
        {
            string response = ServerApi.Send("HISTORY", new HistoryPayload
            {
                Email = email_login,
                Password = password_login,
                ConversationId = conversationId
            });
            List<MessagePayload> messages = ServerApi.DecodeData<List<MessagePayload>>(response);
            chatview.Items.Clear();
            foreach (MessagePayload message in messages)
                AddMessage($"{message.SenderEmail}: {message.MessageText}");
        }

        // Kết nối client tới server chat.
        private void ConnectToChatServer()
        {
            try
            {
                var socket = new Socket(AddressFamily.InterNetwork,
                    SocketType.Stream, ProtocolType.Tcp);
                socket.Connect(ServerApi.Host, ServerApi.Port);
                chatSocket = socket;
                var stream = new NetworkStream(socket, ownsSocket: false);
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

        // Gửi một lệnh dạng dòng cho server.
        private void SendServerCommand(string command)
        {
            lock (sendLock) chatWriter?.WriteLine(command);
        }

        // Gửi tin khi người dùng bấm nút.
        private void sendbtn_Click(object? sender, EventArgs e) => SendMessage();

        // Gửi tin khi nhấn Enter trong ô nhập.
        private void clienttxtbox_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SendMessage();
            }
        }

        // Kiểm tra và gửi tin trong conversation đang mở.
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
                AddMessage("Mất kết nối với server.");
            }
        }

        // Nhận tin server gửi về và cập nhật giao diện.
        private void ReceiveMessages()
        {
            try
            {
                while (!closing && chatReader != null)
                {
                    string? line = chatReader.ReadLine();
                    if (line == null) break;
                    string[] parts = line.Split('|', 3);
                    if (parts.Length == 3 && parts[0] == "MSG")
                    {
                        string display = $"{parts[1]}: {parts[2]}";
                        if (!IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(() => AddMessage(display)));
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
        }

        // Thêm một tin nhắn vào khung chat.
        private void AddMessage(string message)
        {
            if (IsDisposed) return;
            chatview.Items.Add(new ListViewItem(message));
            if (chatview.Items.Count > 0)
                chatview.EnsureVisible(chatview.Items.Count - 1);
        }

        // Đóng kết nối khi cửa sổ chat đóng.
        private void Main_FormClosed(object? sender, FormClosedEventArgs e)
        {
            closing = true;
            try { chatSocket?.Shutdown(SocketShutdown.Both); } catch { }
            try { chatReader?.Dispose(); } catch { }
            try { chatWriter?.Dispose(); } catch { }
            try { chatSocket?.Close(); } catch { }
            chatSocket = null;
        }

        // Đóng cửa sổ chat và quay lại màn hình đăng nhập.
        private void logout()
        {
            Close();
            startmenu.Show();
        }

        // Xử lý khi bấm biểu tượng đăng xuất.
        private void logoutpic_Click(object sender, EventArgs e) => logout();

        // Mở cửa sổ thông tin tài khoản.
        private void avatarpic_Click(object sender, EventArgs e)
        {
            using var thongtin = new Thongtintaikhoan(email_login, password_login);
            thongtin.ShowDialog();
        }

        // Giữ tên hiển thị và email riêng để giao diện hiện tên nhưng chat dùng email.
        private sealed class ContactItem
        {
            public string Username { get; }
            public string DisplayName { get; }
            public string Email { get; }

            public ContactItem(string username, string displayName, string email)
            {
                Username = username;
                DisplayName = displayName;
                Email = email;
            }

            public override string ToString() => DisplayName;
        }

        private sealed class ContactPayload
        {
            public ContactPayload() { }
            public string Username { get; set; } = "";
            public string Email { get; set; } = "";
        }

        private sealed class ConversationPayload : CredentialsPayload
        {
            public string OtherEmail { get; set; } = "";
        }

        private sealed class HistoryPayload : CredentialsPayload
        {
            public int ConversationId { get; set; }
        }

        private sealed class MessagePayload
        {
            public MessagePayload() { }
            public string SenderEmail { get; set; } = "";
            public string MessageText { get; set; } = "";
        }

        // Xử lý sự kiện vẽ panel chat.
        private void chatpanel_Paint(object sender, PaintEventArgs e) { }
        // Xử lý sự kiện tải UserControl.
        private void userControl11_Load(object sender, EventArgs e) { }

        private void pictureBox4_Click(object sender, EventArgs e)
        {
            using var requestForm = new friendrequests(email_login, password_login);
            requestForm.ShowDialog(this);

            // Sau khi chấp nhận lời mời, tải lại để người bạn mới xuất hiện ngay.
            try
            {
                LoadContacts();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không tải lại được danh sách bạn bè: " + ex.Message,
                    "Lỗi server", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}



