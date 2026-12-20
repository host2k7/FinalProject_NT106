using SampleChatApp.Ui;
using System.Drawing;
using System.Windows.Forms;

namespace SampleChatApp
{
    public partial class friendrequests : Form
    {
        private readonly string email_login;
        private readonly string password_login;
        private Panel? sendRequestPanel;
        private TextBox? usernameInput;
        private TextBox? nametagInput;

        public friendrequests(string email_login, string password_login)
        {
            InitializeComponent();
            this.email_login = email_login;
            this.password_login = password_login;
            requestsFlow.SizeChanged += (_, _) => ResizeRequestRows();

            Text = "Bạn bè";
            Theme.StyleForm(this);
            titleLabel.ForeColor = Theme.Text;
            titleLabel.Font = Theme.Title;
            titleLabel.Padding = new Padding(16, 0, 0, 0);
            loimoi_btn.Text = "Thêm bạn";
            loimoi_btn.Bounds = new Rectangle(ClientSize.Width - 124, 9, 108, 30);
            loimoi_btn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Theme.StylePrimary(loimoi_btn);
            loimoi_btn.BringToFront();
        }

        private async void friendrequests_Load(object? sender, EventArgs e)
        {
            await LoadRequestsAsync();
        }

        private async Task LoadRequestsAsync()
        {
            requestsFlow.Controls.Clear();

            try
            {
                string response = await Task.Run(() => ServerApi.Send(
                    "FRIEND_REQUESTS",
                    new CredentialsPayload
                    {
                        Email = email_login,
                        Password = password_login
                    }));

                List<FriendRequestView> requests =
                    ServerApi.DecodeData<List<FriendRequestView>>(response);

                if (requests.Count == 0)
                {
                    requestsFlow.Controls.Add(new Label
                    {
                        Text = "Không có lời mời kết bạn mới.",
                        AutoSize = true,
                        ForeColor = Color.FromArgb(190, 190, 190),
                        Margin = new Padding(8, 12, 8, 8)
                    });
                    return;
                }

                foreach (FriendRequestView request in requests)
                    requestsFlow.Controls.Add(CreateRequestRow(request));
            }
            catch (Exception ex)
            {
                requestsFlow.Controls.Add(new Label
                {
                    Text = "Không tải được lời mời: " + ex.Message,
                    AutoSize = true,
                    ForeColor = Color.IndianRed,
                    Margin = new Padding(8, 12, 8, 8)
                });
            }
        }

        private Control CreateRequestRow(FriendRequestView request)
        {
            var row = new TableLayoutPanel
            {
                Width = RequestRowWidth(),
                Height = 66,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(8),
                Margin = new Padding(4, 4, 4, 4),
                BackColor = Theme.List
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23));

            var senderLabel = new Label
            {
                Text = $"{request.Username}#{request.Nametag}",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                ForeColor = Color.White,
                Padding = new Padding(7, 0, 4, 0)
            };

            var acceptButton = new Button
            {
                Text = "Đồng ý",
                Dock = DockStyle.Fill,
                Margin = new Padding(3),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White
            };
            acceptButton.FlatAppearance.BorderSize = 0;

            var rejectButton = new Button
            {
                Text = "Bỏ qua",
                Dock = DockStyle.Fill,
                Margin = new Padding(3),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White
            };
            rejectButton.FlatAppearance.BorderSize = 0;
            Theme.StylePrimary(acceptButton);
            Theme.StyleSecondary(rejectButton);
            senderLabel.ForeColor = Theme.Text;
            senderLabel.Font = Theme.Bold;

            acceptButton.Click += async (_, _) =>
                await RespondToRequestAsync(request, row, accept: true);
            rejectButton.Click += async (_, _) =>
                await RespondToRequestAsync(request, row, accept: false);

            row.Controls.Add(senderLabel, 0, 0);
            row.Controls.Add(acceptButton, 1, 0);
            row.Controls.Add(rejectButton, 2, 0);
            return row;
        }

        private int RequestRowWidth() => Math.Max(300, requestsFlow.ClientSize.Width - 28);

        private void ResizeRequestRows()
        {
            int width = RequestRowWidth();
            foreach (Control control in requestsFlow.Controls)
            {
                if (control is TableLayoutPanel row)
                    row.Width = width;
            }
        }

        private async Task RespondToRequestAsync(
            FriendRequestView request, Control row, bool accept)
        {
            foreach (Control control in row.Controls)
                control.Enabled = false;

            string command = accept ? "FRIEND_ACCEPT" : "FRIEND_REJECT";
            string expected = accept ? "OK|ACCEPTED" : "OK|REJECTED";

            try
            {
                string response = await Task.Run(() => ServerApi.Send(
                    command,
                    new FriendRequestActionPayload
                    {
                        Email = email_login,
                        Password = password_login,
                        RequesterEmail = request.RequesterEmail
                    }));

                if (response == expected)
                {
                    requestsFlow.Controls.Remove(row);
                    row.Dispose();
                    if (requestsFlow.Controls.Count == 0)
                    {
                        requestsFlow.Controls.Add(new Label
                        {
                            Text = "Không có lời mời kết bạn mới.",
                            AutoSize = true,
                            ForeColor = Color.FromArgb(190, 190, 190),
                            Margin = new Padding(8, 12, 8, 8)
                        });
                    }
                    return;
                }

                foreach (Control control in row.Controls)
                    control.Enabled = true;
                MessageBox.Show(
                    response == "ERR|REQUEST_NOT_FOUND"
                        ? "Lời mời này đã được xử lý hoặc không còn tồn tại."
                        : "Server không xử lý được lời mời: " + response,
                    "Lời mời kết bạn",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                foreach (Control control in row.Controls)
                    control.Enabled = true;
                MessageBox.Show(
                    "Không kết nối được tới Server: " + ex.Message,
                    "Lỗi kết nối",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private sealed class FriendRequestView
        {
            public FriendRequestView() { }
            public string RequesterEmail { get; set; } = "";
            public string Username { get; set; } = "";
            public string Nametag { get; set; } = "";
        }

        private sealed class FriendRequestActionPayload : CredentialsPayload
        {
            public string RequesterEmail { get; set; } = "";
        }

        private void loimoi_btn_Click(object sender, EventArgs e)
        {
            if (sendRequestPanel == null)
                CreateSendRequestPanel();

            sendRequestPanel!.Visible = true;
            sendRequestPanel.BringToFront();
            usernameInput!.Focus();
        }

        private void CreateSendRequestPanel()
        {
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(35, 36, 40),
                Padding = new Padding(18),
                Visible = false
            };
            sendRequestPanel = panel;

            var heading = new Label
            {
                Text = "Gửi lời mời kết bạn",
                Dock = DockStyle.Top,
                Height = 48,
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var usernameLabel = new Label
            {
                Text = "Username",
                Location = new Point(18, 76),
                AutoSize = true,
                ForeColor = Color.White
            };
            var usernameBox = new TextBox
            {
                Location = new Point(18, 100),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Width = Math.Max(240, panel.ClientSize.Width - 54),
                PlaceholderText = "Nhập username"
            };
            usernameInput = usernameBox;

            var nametagLabel = new Label
            {
                Text = "Nametag",
                Location = new Point(18, 145),
                AutoSize = true,
                ForeColor = Color.White
            };
            var nametagBox = new TextBox
            {
                Location = new Point(18, 169),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Width = Math.Max(240, panel.ClientSize.Width - 54),
                PlaceholderText = "Nhập nametag"
            };
            nametagInput = nametagBox;

            var sendButton = new Button
            {
                Text = "Send",
                Location = new Point(18, 218),
                Size = new Size(100, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left,
                ForeColor = Color.White
            };
            sendButton.Click += async (_, _) => await SendFriendRequestAsync(sendButton);

            var backButton = new Button
            {
                Text = "Quay lại",
                Location = new Point(128, 218),
                Size = new Size(100, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left,
                ForeColor = Color.White
            };
            backButton.Click += (_, _) => panel.Visible = false;

            panel.SizeChanged += (_, _) =>
            {
                int width = Math.Max(240, panel.ClientSize.Width - 54);
                usernameBox.Width = width;
                nametagBox.Width = width;
            };

            panel.Controls.Add(heading);
            panel.Controls.Add(usernameLabel);
            panel.Controls.Add(usernameBox);
            panel.Controls.Add(nametagLabel);
            panel.Controls.Add(nametagBox);
            panel.Controls.Add(sendButton);
            panel.Controls.Add(backButton);
            Controls.Add(panel);

            panel.BackColor = Theme.Chat;
            heading.Font = Theme.Title;
            heading.ForeColor = Theme.Text;
            foreach (Label l in new[] { usernameLabel, nametagLabel }) { l.ForeColor = Theme.Muted; l.Font = Theme.Bold; }
            Theme.StyleInput(usernameBox);
            Theme.StyleInput(nametagBox);
            sendButton.Text = "Gửi lời mời";
            sendButton.Width = 120;
            backButton.Left = sendButton.Right + 10;
            Theme.StylePrimary(sendButton);
            Theme.StyleSecondary(backButton);
        }

        private async Task SendFriendRequestAsync(Button sendButton)
        {
            string username = usernameInput?.Text.Trim() ?? "";
            string nametag = nametagInput?.Text.Trim() ?? "";
            if (username.Length == 0 || nametag.Length == 0)
            {
                MessageBox.Show("Hãy nhập username và nametag.", "Lời mời kết bạn",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            sendButton.Enabled = false;
            try
            {
                string response = await Task.Run(() => ServerApi.Send(
                    "FRIEND_SEND",
                    new FriendSendPayload
                    {
                        Email = email_login,
                        Password = password_login,
                        Username = username,
                        Nametag = nametag
                    }));

                switch (response)
                {
                    case "OK|REQUEST_SENT":
                        MessageBox.Show("Đã gửi lời mời kết bạn.", "Lời mời kết bạn",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        usernameInput?.Clear();
                        nametagInput?.Clear();
                        sendRequestPanel!.Visible = false;
                        break;
                    case "ERR|NOT_FOUND":
                        MessageBox.Show("Không tồn tại", "Lời mời kết bạn",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case "ERR|ALREADY_FRIENDS":
                        MessageBox.Show("Hai tài khoản đã là bạn bè.", "Lời mời kết bạn",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case "ERR|ALREADY_SENT":
                        MessageBox.Show("Bạn đã gửi lời mời cho người này.", "Lời mời kết bạn",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case "ERR|SELF_REQUEST":
                        MessageBox.Show("Bạn không thể gửi lời mời cho chính mình.", "Lời mời kết bạn",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case "ERR|INCOMING_PENDING":
                        MessageBox.Show("Người này đã gửi lời mời cho bạn. Hãy xử lý lời mời trong danh sách.",
                            "Lời mời kết bạn", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case "ERR|REQUEST_EXISTS":
                    case "ERR|ALREADY_USED":
                        MessageBox.Show("Lời mời kết bạn giữa hai tài khoản đã tồn tại.",
                            "Lời mời kết bạn", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case "ERR|INVALID_CREDENTIALS":
                        MessageBox.Show("Phiên đăng nhập không hợp lệ. Hãy đăng nhập lại.",
                            "Lời mời kết bạn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        break;
                    default:
                        MessageBox.Show("Không gửi được lời mời: " + response,
                            "Lỗi server", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        break;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không kết nối được tới Server: " + ex.Message,
                    "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed)
                    sendButton.Enabled = true;
            }
        }

        private sealed class FriendSendPayload : CredentialsPayload
        {
            public string Username { get; set; } = "";
            public string Nametag { get; set; } = "";
        }
    }
}
