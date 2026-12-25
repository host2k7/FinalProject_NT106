using SampleChatApp.Ui;

namespace SampleChatApp
{
    // Chia sẻ màn hình trong cuộc trò chuyện đang mở (nhóm hoặc 1-1).
    public partial class Main
    {
        private ScreenSharer? screenSharer;
        private Form? screenShareBar;

        // Nút trên thanh tiêu đề: đang chia sẻ thì dừng; có người khác đang chia sẻ thì mời xem.
        private async Task ToggleScreenShareAsync()
        {
            if (screenSharer != null) { StopScreenShare(); return; }
            if (conversations.Selected is not ConversationItem { ConversationId: int id } item)
            {
                MessageBox.Show(this, "Hãy chọn một nhóm trước.", "Chia sẻ màn hình");
                return;
            }

            ScreenConnection connection;
            try { connection = await Task.Run(() => ScreenConnection.Open(Creds, id, "share")); }
            catch
            {
                MessageBox.Show(this, "Không kết nối được tới server.", "Chia sẻ màn hình",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (IsDisposed) { connection.Dispose(); return; }

            if (connection.Response != "OK")
            {
                connection.Dispose();
                if (connection.Response.StartsWith("ERR|BUSY|", StringComparison.Ordinal))
                {
                    string current = NameOf(connection.Response["ERR|BUSY|".Length..]);
                    if (MessageBox.Show(this, $"{current} đang chia sẻ màn hình. Bạn muốn xem không?",
                        "Chia sẻ màn hình", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        await OpenScreenViewerAsync(id);
                }
                else
                    MessageBox.Show(this, "Không chia sẻ được màn hình: " + connection.Response, "Chia sẻ màn hình",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var sharer = new ScreenSharer(connection, id);
            screenSharer = sharer;
            sharer.Stopped += () =>
            {
                // Chỉ dọn nếu vẫn là lần chia sẻ này (người dùng có thể đã dừng rồi chia sẻ lại).
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(new Action(() => { if (screenSharer == sharer) StopScreenShare(); }));
            };
            ShowScreenShareBar(item.DisplayName);
        }

        private void StopScreenShare()
        {
            screenSharer?.Dispose();
            screenSharer = null;
            Form? bar = screenShareBar;
            screenShareBar = null;
            bar?.Close();
        }

        // Thanh nhỏ luôn nổi trên cùng để dừng chia sẻ kể cả khi thu nhỏ app.
        private void ShowScreenShareBar(string title)
        {
            var bar = new Form
            {
                FormBorderStyle = FormBorderStyle.FixedToolWindow,
                Text = "Chia sẻ màn hình",
                TopMost = true,
                ShowInTaskbar = false,
                BackColor = Theme.Nav,
                ClientSize = new Size(360, 56),
                StartPosition = FormStartPosition.Manual
            };
            Rectangle area = Screen.PrimaryScreen!.WorkingArea;
            bar.Location = new Point(area.Left + (area.Width - bar.Width) / 2, area.Top + 8);

            var label = new Label
            {
                Text = $"Bạn đang chia sẻ màn hình với {title}",
                ForeColor = Theme.Text, Font = Theme.Body, AutoEllipsis = true,
                Bounds = new Rectangle(12, 0, 230, 56), TextAlign = ContentAlignment.MiddleLeft
            };
            var stop = new Button
            {
                Text = "Dừng chia sẻ", FlatStyle = FlatStyle.Flat, BackColor = Theme.Danger,
                ForeColor = Color.White, Font = Theme.Bold, Bounds = new Rectangle(250, 12, 100, 32)
            };
            stop.FlatAppearance.BorderSize = 0;
            stop.Click += (_, _) => StopScreenShare();
            bar.Controls.Add(label);
            bar.Controls.Add(stop);
            bar.FormClosed += (_, _) => { if (screenShareBar == bar) StopScreenShare(); };

            screenShareBar = bar;
            bar.Show(this);
        }

        private async Task OpenScreenViewerAsync(int conversationId)
        {
            ScreenConnection connection;
            try { connection = await Task.Run(() => ScreenConnection.Open(Creds, conversationId, "view")); }
            catch
            {
                MessageBox.Show(this, "Không kết nối được tới server.", "Chia sẻ màn hình");
                return;
            }
            if (IsDisposed) { connection.Dispose(); return; }
            if (!connection.Response.StartsWith("OK|", StringComparison.Ordinal))
            {
                connection.Dispose();
                MessageBox.Show(this, connection.Response == "ERR|NO_SHARE"
                    ? "Không còn ai chia sẻ màn hình." : "Không xem được: " + connection.Response, "Chia sẻ màn hình");
                return;
            }

            string sharer = NameOf(connection.Response[3..]);
            string title = conversations.FindByConversation(conversationId)?.DisplayName ?? "";
            new ScreenViewerForm(connection, sharer, title).Show(this);
        }

        // SCREEN_ON|<conversationId>|<email>: hỏi thành viên khác có muốn xem không.
        private void OnScreenShareStarted(string line)
        {
            string[] parts = line.Split('|');
            if (parts.Length < 3 || !int.TryParse(parts[1], out int id)) return;
            if (string.Equals(parts[2], email_login, StringComparison.OrdinalIgnoreCase)) return;

            string title = conversations.FindByConversation(id)?.DisplayName ?? "cuộc trò chuyện";
            if (MessageBox.Show(this, $"{NameOf(parts[2])} đang chia sẻ màn hình trong {title}. Bạn muốn xem không?",
                "Chia sẻ màn hình", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                _ = OpenScreenViewerAsync(id);
        }
    }
}
