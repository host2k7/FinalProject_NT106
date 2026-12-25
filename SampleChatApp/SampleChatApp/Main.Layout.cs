using SampleChatApp.Ui;

namespace SampleChatApp
{
    // Bố cục + màu + icon của cửa sổ chính, đặt lúc chạy để không phải sửa Main.Designer.cs.
    public partial class Main
    {
        private GlyphButton attachButton = null!;
        private GlyphButton sendButton = null!;
        private RoundedPanel messageHost = null!;

        private void ApplyLayout()
        {
            SuspendLayout();
            BackColor = Theme.Chat;
            MinimumSize = new Size(940, 600);
            Font = Theme.Body;

            // Ẩn icon ảnh cũ (đen trên nền trắng ngà), thay bằng icon dạng font.
            foreach (Control old in new Control[] { grouppic, dmpic, avatarpic, logoutpic, settingpic,
                         pictureBox1, callbtn, filespic, timkiemicon, pictureBox4, sendbtn })
                old.Visible = false;

            LayoutNavigation();
            LayoutConversationColumn();
            LayoutChatColumn();

            // Thứ tự dock: cột trái dock trước, khung chat (Fill) dock sau cùng.
            navi_panel.SendToBack();
            danhsachvatk.BringToFront();
            chatpanel.BringToFront();
            ResumeLayout(true);
        }

        private void LayoutNavigation()
        {
            navi_panel.Dock = DockStyle.Left;
            navi_panel.Width = 72;
            navi_panel.BorderStyle = BorderStyle.None;
            navi_panel.BackColor = Theme.Nav;

            var profile = NavButton(Theme.Glyph.Contact, "Thông tin tài khoản", 12);
            profile.Click += (s, e) => avatarpic_Click(s!, e);
            var messages = NavButton(Theme.Glyph.Message, "Tin nhắn", 72);
            messages.Active = true;
            var friends = NavButton(Theme.Glyph.People, "Lời mời kết bạn", 128);
            friends.Click += (s, e) => pictureBox4_Click(s!, e);

            var logout = NavButton(Theme.Glyph.SignOut, "Đăng xuất", navi_panel.Height - 64);
            logout.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            logout.Click += (s, e) => logoutpic_Click(s!, e);
            var settings = NavButton(Theme.Glyph.Settings, "Cài đặt", navi_panel.Height - 120);
            settings.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        }

        private GlyphButton NavButton(string glyph, string tooltip, int top)
        {
            var b = Theme.IconButton(glyph, tooltip, 48);
            b.GlyphSize = 16F;
            b.Location = new Point(12, top);
            navi_panel.Controls.Add(b);
            return b;
        }

        private void LayoutConversationColumn()
        {
            danhsachvatk.Dock = DockStyle.Left;
            danhsachvatk.Width = 300;
            danhsachvatk.BorderStyle = BorderStyle.None;
            danhsachvatk.BackColor = Theme.List;

            timkiem.Dock = DockStyle.Top;
            timkiem.Height = 56;
            timkiem.BackColor = Theme.List;
            timkiem.Paint += (_, e) =>
            {
                using var pen = new Pen(Theme.Divider);
                e.Graphics.DrawLine(pen, 0, timkiem.Height - 1, timkiem.Width, timkiem.Height - 1);
            };

            timkiemtxtbox.PlaceholderText = "Tìm cuộc trò chuyện";
            timkiemtxtbox.Bounds = new Rectangle(36, 16, 200, 24);
            timkiemtxtbox.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            RoundedPanel searchHost = (RoundedPanel)Theme.StyleInput(timkiemtxtbox, Theme.Nav);
            searchHost.Padding = new Padding(30, 0, 8, 0);
            searchHost.Bounds = new Rectangle(12, 12, 192, 32);
            var searchIcon = Theme.IconButton(Theme.Glyph.Search, "Tìm", 28);
            searchIcon.GlyphSize = 10F;
            searchIcon.Location = new Point(2, 2);
            searchIcon.Click += (_, _) => conversations.ApplyFilter(timkiemtxtbox.Text);
            searchHost.Controls.Add(searchIcon);
            var newGroup = Theme.IconButton(Theme.Glyph.Add, "Tạo nhóm chat", 36);
            newGroup.Location = new Point(208, 10);
            newGroup.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            newGroup.Click += async (_, _) => await CreateGroupAsync();
            timkiem.Controls.Add(newGroup);
            var addFriend = Theme.IconButton(Theme.Glyph.AddFriend, "Kết bạn / lời mời kết bạn", 36);
            addFriend.Location = new Point(252, 10);
            addFriend.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            addFriend.Click += (s, e) => pictureBox4_Click(s!, e);
            timkiem.Controls.Add(addFriend);

            danhsachlienhe.Dock = DockStyle.Fill;
            danhsachlienhe.BackColor = Theme.List;
            danhsachlienhe.BorderStyle = BorderStyle.None;
            contactHeader.BackColor = Theme.List;
            contactHeader.ForeColor = Theme.Faint;
            contactHeader.Font = new Font("Segoe UI Semibold", 8.5F);
            contactHeader.Padding = new Padding(16, 6, 0, 0);
            contactHeader.Height = 36;
            danhsachlienhe.BringToFront();
        }

        private void LayoutChatColumn()
        {
            chatpanel.Dock = DockStyle.Fill;
            chatpanel.BackColor = Theme.Chat;
            chatpanel.BorderStyle = BorderStyle.None;

            // Header: tên người đang chat + 3 nút (giữ theo yêu cầu, chưa có chức năng).
            tenlienhevachucnangpanel.Dock = DockStyle.Top;
            tenlienhevachucnangpanel.Height = 56;
            tenlienhevachucnangpanel.BackColor = Theme.Chat;
            tenlienhevachucnangpanel.BorderStyle = BorderStyle.None;
            tenlienhevachucnangpanel.Paint += (_, e) =>
            {
                using var pen = new Pen(Theme.Divider);
                int y = tenlienhevachucnangpanel.Height - 1;
                e.Graphics.DrawLine(pen, 0, y, tenlienhevachucnangpanel.Width, y);
            };
            tenlienhevachucnangpanel.Resize += (_, _) => tenlienhevachucnangpanel.Invalidate();
            tenlienhe.AutoSize = false;
            tenlienhe.Bounds = new Rectangle(20, 0, 400, 55); // 55 để không che đường kẻ ở y=55
            tenlienhe.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            tenlienhe.TextAlign = ContentAlignment.MiddleLeft;
            tenlienhe.Font = Theme.Title;
            tenlienhe.ForeColor = Theme.Text;
            tenlienhe.AutoEllipsis = true;
            tenlienhe.Text = "Chọn một cuộc trò chuyện";

            int right = tenlienhevachucnangpanel.Width - 16;
            var headerButtons = new (string glyph, string tip, Action? onClick)[]
            {
                (Theme.Glyph.AddFriend, "Thêm thành viên nhóm", () => _ = AddGroupMembersAsync()),
                (Theme.Glyph.Screen, "Chia sẻ màn hình", () => _ = ToggleScreenShareAsync()),
                (Theme.Glyph.Copy,  "Sao chép",  null),
                (Theme.Glyph.Video, "Gọi video", null),
                (Theme.Glyph.Phone, "Gọi thoại", () => StartVoiceCall())
            };

            foreach (var (glyph, tip, onClick) in headerButtons)
            {
                var b = Theme.IconButton(glyph, tip, 36);
                if (onClick != null)
                    b.Click += (_, _) => onClick();

                right -= 40;
                b.Location = new Point(right, 10);
                b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                tenlienhevachucnangpanel.Controls.Add(b);
            }
            tenlienhe.Width = right - tenlienhe.Left - 8;

            // Ô nhập: khối bo góc chứa nút +, ô chữ, nút gửi.
            textpanel.Dock = DockStyle.Bottom;
            textpanel.Height = 72;
            textpanel.BackColor = Theme.Chat;
            textpanel.BorderStyle = BorderStyle.None;

            messageHost = new RoundedPanel
            {
                Fill = Theme.Input,
                Radius = 8,
                BackColor = Theme.Chat,
                Bounds = new Rectangle(16, 8, textpanel.Width - 32, 48),
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
            };
            textpanel.Controls.Add(messageHost);

            attachButton = Theme.IconButton(Theme.Glyph.Add, "Gửi file hoặc ảnh (tối đa 50 MB)", 32);
            attachButton.Circle = true;
            attachButton.FillColor = Theme.Hex(0x4E5058);
            attachButton.GlyphSize = 11F;
            attachButton.Location = new Point(10, 8);
            attachButton.Click += async (_, _) => await AttachFileAsync();

            sendButton = Theme.IconButton(Theme.Glyph.Send, "Gửi (Enter)", 32);
            sendButton.Location = new Point(messageHost.Width - 42, 8);
            sendButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            sendButton.Click += (_, _) => SendMessage();

            clienttxtbox.Parent?.Controls.Remove(clienttxtbox);
            clienttxtbox.BorderStyle = BorderStyle.None;
            clienttxtbox.BackColor = Theme.Input;
            clienttxtbox.ForeColor = Theme.Text;
            clienttxtbox.Font = new Font("Segoe UI", 11F);
            clienttxtbox.PlaceholderText = "Nhắn tin...";
            clienttxtbox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            clienttxtbox.Bounds = new Rectangle(52, (48 - clienttxtbox.Height) / 2, messageHost.Width - 104, clienttxtbox.Height);

            messageHost.Controls.Add(attachButton);
            messageHost.Controls.Add(clienttxtbox);
            messageHost.Controls.Add(sendButton);

            doanchatpanel.Dock = DockStyle.Fill;
            doanchatpanel.BackColor = Theme.Chat;
            doanchatpanel.BorderStyle = BorderStyle.None;
            chatview.Dock = DockStyle.Fill;
            chatview.BackColor = Theme.Chat;
            chatview.ForeColor = Theme.Text;
            chatview.BorderStyle = BorderStyle.None;
            doanchatpanel.BringToFront();
        }
    }
}

