using System.Drawing;
using System.Drawing.Drawing2D;

namespace SampleChatApp.Ui
{
    // Thành viên của một phòng chat nhóm (JSON của lệnh CONTACTS).
    internal sealed class GroupMember
    {
        public string Email { get; set; } = "";
        public string Username { get; set; } = "";
    }

    // Một dòng trong danh sách = một người bạn hoặc một phòng chat nhóm (IsGroup).
    // Tên thuộc tính trùng JSON của lệnh CONTACTS. Với nhóm: Username = tên nhóm, Email = "group:<id>".
    internal sealed class ConversationItem
    {
        public string Username { get; set; } = "";
        public string Email { get; set; } = "";
        public int? ConversationId { get; set; }
        public string? LastText { get; set; }
        public bool LastIsFile { get; set; }
        public string? LastSenderEmail { get; set; }
        public DateTime? LastAt { get; set; }
        public int UnreadCount { get; set; }
        public bool IsGroup { get; set; }
        public bool VoiceActive { get; set; }
        public List<GroupMember>? Members { get; set; }

        public string DisplayName => string.IsNullOrWhiteSpace(Username) ? Email : Username;
        public override string ToString() => DisplayName; // UI Automation đọc tên này
    }

    // Danh sách cuộc trò chuyện kiểu Messenger: avatar, tên, tin cuối, giờ, huy hiệu chưa đọc.
    internal sealed class ConversationList : ListBox
    {
        private readonly List<ConversationItem> all = new();
        private string filter = "";
        private int hoverIndex = -1;
        private bool rebuilding;
        private bool showGroups;

        public string MyEmail { get; set; } = "";
        public ConversationItem? Selected => SelectedItem as ConversationItem;

        // Phát sau mỗi lần danh sách/số chưa đọc đổi, để tab "Cá nhân"/"Nhóm" cập nhật huy hiệu.
        public event EventHandler? Changed;

        // false = tab Cá nhân (bạn bè), true = tab Nhóm.
        public bool ShowGroups
        {
            get => showGroups;
            set
            {
                if (showGroups == value) return;
                showGroups = value;
                Rebuild(Selected?.Email);
            }
        }

        public int UnreadIn(bool groups) => all.Where(i => i.IsGroup == groups).Sum(i => i.UnreadCount);

        public ConversationList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 64;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.List;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }

        // Đổi thứ tự/lọc lại không được coi là người dùng chọn cuộc trò chuyện khác.
        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            if (!rebuilding) base.OnSelectedIndexChanged(e);
        }

        public void SetItems(IEnumerable<ConversationItem> items)
        {
            string? selectedEmail = Selected?.Email;
            all.Clear();
            all.AddRange(items);
            Rebuild(selectedEmail);
        }

        public void ApplyFilter(string usernameFilter)
        {
            filter = usernameFilter.Trim();
            Rebuild(Selected?.Email);
        }

        public ConversationItem? FindByConversation(int conversationId) =>
            all.FirstOrDefault(i => i.ConversationId == conversationId);
        // Chọn cuộc trò chuyện theo id (vd. nhóm vừa tạo); phát SelectedIndexChanged như người dùng bấm.
        public bool SelectConversation(int conversationId)
        {
            if (FindByConversation(conversationId) is ConversationItem target)
                ShowGroups = target.IsGroup; // nhóm vừa tạo nằm ở tab Nhóm
            int idx = base.Items.Cast<object>().ToList()
                .FindIndex(o => o is ConversationItem c && c.ConversationId == conversationId);
            if (idx < 0) return false;
            SelectedIndex = idx;
            return true;
        }

        // Tên một thành viên trong các nhóm (người chưa là bạn thì danh bạ không có).
        public string? FindMemberName(string email)
        {
            string e = email.Trim();
            foreach (ConversationItem item in all)
            {
                GroupMember? m = item.Members?.FirstOrDefault(x =>
                    string.Equals(x.Email, e, StringComparison.OrdinalIgnoreCase));
                if (m != null && !string.IsNullOrWhiteSpace(m.Username)) return m.Username;
            }
            return null;
        }

        // Bạn bè (không tính nhóm) để chọn khi tạo nhóm.
        public IReadOnlyList<ConversationItem> Friends() => all.Where(i => !i.IsGroup).ToList();

        public ConversationItem? FindByEmail(string email) =>
            all.FirstOrDefault(i => string.Equals(i.Email, email.Trim(), StringComparison.OrdinalIgnoreCase));

        // Cập nhật dòng theo tin mới và đưa lên đầu. false = chưa có conversation này trong danh sách.
        public bool ApplyPush(PushMessage p, bool isOpen)
        {
            ConversationItem? item = FindByConversation(p.ConversationId);
            if (item == null) return false;

            item.LastText = p.Text;
            item.LastIsFile = p.FileId != null;
            item.LastSenderEmail = p.SenderEmail;
            item.LastAt = p.SentAtUtc;
            bool mine = string.Equals(p.SenderEmail.Trim(), MyEmail.Trim(), StringComparison.OrdinalIgnoreCase);
            if (!isOpen && !mine) item.UnreadCount++;

            all.Remove(item);
            all.Insert(0, item);
            Rebuild(Selected?.Email);
            return true;
        }

        public void MarkRead(int conversationId)
        {
            ConversationItem? item = FindByConversation(conversationId);
            if (item == null || item.UnreadCount == 0) return;
            item.UnreadCount = 0;
            Invalidate();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Rebuild(string? selectedEmail)
        {
            rebuilding = true;
            try
            {
                BeginUpdate();
                base.Items.Clear();
                bool anyInTab = false;
                foreach (var item in all.Where(i => i.IsGroup == showGroups))
                {
                    anyInTab = true;
                    if (filter.Length == 0 || item.Username.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        base.Items.Add(item);
                }
                if (base.Items.Count == 0)
                    base.Items.Add(anyInTab ? "Không tìm thấy cuộc trò chuyện phù hợp."
                        : showGroups ? "Chưa có nhóm nào. Bấm + để tạo nhóm."
                        : "Chưa có bạn bè. Bấm biểu tượng kết bạn để thêm.");
                if (selectedEmail != null)
                {
                    int idx = base.Items.Cast<object>().ToList().FindIndex(o =>
                        o is ConversationItem c && string.Equals(c.Email, selectedEmail, StringComparison.OrdinalIgnoreCase));
                    SelectedIndex = idx;
                }
                EndUpdate();
            }
            finally { rebuilding = false; }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = IndexFromPoint(e.Location);
            if (idx != hoverIndex) { hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hoverIndex = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Theme.List)) g.FillRectangle(bg, e.Bounds);
            if (e.Index < 0 || e.Index >= base.Items.Count) return;

            if (base.Items[e.Index] is not ConversationItem item)
            {
                var r = Rectangle.Inflate(e.Bounds, -16, 0);
                TextRenderer.DrawText(g, base.Items[e.Index]?.ToString(), Theme.Small, r, Theme.Faint,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }

            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool unread = item.UnreadCount > 0;
            var row = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 2, e.Bounds.Width - 16, e.Bounds.Height - 4);
            if (selected || e.Index == hoverIndex)
            {
                using var path = Theme.Rounded(row, 6);
                using var brush = new SolidBrush(selected ? Theme.Selected : Theme.Hover);
                g.FillPath(brush, path);
            }

            var avatar = new Rectangle(row.X + 8, row.Y + (row.Height - 40) / 2, 40, 40);
            Theme.DrawAvatar(g, avatar, item.DisplayName, item.Email);

            int textLeft = avatar.Right + 12;
            string time = item.LastAt is DateTime at ? ChatFormat.ListTime(at, DateTime.Now) : "";
            Size timeSize = TextRenderer.MeasureText(time, Theme.Small);
            int timeLeft = row.Right - 10 - timeSize.Width;

            Color nameColor = unread || selected ? Theme.Text : Theme.Muted;
            var nameRect = new Rectangle(textLeft, row.Y + 10, timeLeft - textLeft - 6, 22);
            TextRenderer.DrawText(g, item.DisplayName, unread ? Theme.Bold : Theme.Body, nameRect, nameColor,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, time, Theme.Small, new Point(timeLeft, row.Y + 13), unread ? Theme.Text : Theme.Faint);

            string badge = ChatFormat.Badge(item.UnreadCount);
            int previewRight = row.Right - 10;
            if (badge.Length > 0)
            {
                using var badgeFont = new Font("Segoe UI Semibold", 8F);
                Size bs = TextRenderer.MeasureText(badge, badgeFont);
                var pill = new Rectangle(row.Right - 10 - Math.Max(20, bs.Width + 8), row.Y + 34, Math.Max(20, bs.Width + 8), 18);
                using (var path = Theme.Rounded(pill, 9))
                using (var brush = new SolidBrush(Theme.Danger))
                    g.FillPath(brush, path);
                TextRenderer.DrawText(g, badge, badgeFont, pill, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                previewRight = pill.Left - 6;
            }

            string preview = item.VoiceActive ? "● Đang gọi thoại" :
                ChatFormat.Preview(item.LastText, item.LastIsFile, item.LastSenderEmail, MyEmail);
            using var previewFont = new Font(unread ? "Segoe UI Semibold" : "Segoe UI", 9F);
            TextRenderer.DrawText(g, preview, previewFont,
                new Rectangle(textLeft, row.Y + 34, previewRight - textLeft, 20), unread ? Theme.Text : Theme.Faint,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }
}

