using System.Drawing.Drawing2D;

namespace SampleChatApp.Ui
{
    // Thanh 2 tab "Cá nhân" | "Nhóm" phía trên danh sách, mỗi tab có huy hiệu tổng tin chưa đọc.
    internal sealed class ConversationTabs : Control
    {
        private static readonly string[] Labels = { "Cá nhân", "Nhóm" };
        private readonly int[] unread = new int[2];
        private int hover = -1;
        private bool groupsSelected;

        public event EventHandler? SelectionChanged;

        public bool GroupsSelected
        {
            get => groupsSelected;
            set
            {
                if (groupsSelected == value) return;
                groupsSelected = value;
                Invalidate();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public ConversationTabs()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.List;
            Cursor = Cursors.Hand;
            Height = 44;
            AccessibleRole = AccessibleRole.PageTabList;
        }

        public void SetUnread(int direct, int groups)
        {
            if (unread[0] == direct && unread[1] == groups) return;
            unread[0] = direct;
            unread[1] = groups;
            Invalidate();
        }

        private Rectangle Segment(int i)
        {
            int w = (Width - 24) / 2;
            return new Rectangle(12 + i * w, 6, w, Height - 12);
        }

        private int HitTest(Point p) => Segment(0).Contains(p) ? 0 : Segment(1).Contains(p) ? 1 : -1;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        // Đổi tab ngay khi nhấn chuột (giống TabControl của Windows).
        protected override void OnMouseDown(MouseEventArgs e)
        {
            int h = e.Button == MouseButtons.Left ? HitTest(e.Location) : -1;
            if (h >= 0) GroupsSelected = h == 1;
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = new SolidBrush(Theme.Nav))
            using (var path = Theme.Rounded(new Rectangle(8, 4, Width - 16, Height - 8), 8))
                g.FillPath(track, path);

            for (int i = 0; i < 2; i++)
            {
                Rectangle seg = Segment(i);
                bool active = (i == 1) == groupsSelected;
                if (active || i == hover)
                {
                    using var brush = new SolidBrush(active ? Theme.Selected : Theme.Hover);
                    using var path = Theme.Rounded(seg, 6);
                    g.FillPath(brush, path);
                }

                string badge = ChatFormat.Badge(unread[i]);
                using var badgeFont = new Font("Segoe UI Semibold", 8F);
                Font labelFont = active ? Theme.Bold : Theme.Body;
                Size ls = TextRenderer.MeasureText(Labels[i], labelFont);
                Size bs = badge.Length > 0 ? TextRenderer.MeasureText(badge, badgeFont) : Size.Empty;
                int pillW = badge.Length > 0 ? Math.Max(18, bs.Width + 6) : 0;
                int total = ls.Width + (pillW > 0 ? pillW + 4 : 0);
                int x = seg.X + (seg.Width - total) / 2;

                TextRenderer.DrawText(g, Labels[i], labelFont, new Rectangle(x, seg.Y, ls.Width, seg.Height),
                    active ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                if (pillW > 0)
                {
                    var pill = new Rectangle(x + ls.Width + 4, seg.Y + (seg.Height - 18) / 2, pillW, 18);
                    using (var path = Theme.Rounded(pill, 9))
                    using (var brush = new SolidBrush(Theme.Danger))
                        g.FillPath(brush, path);
                    TextRenderer.DrawText(g, badge, badgeFont, pill, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
        }
    }
}
