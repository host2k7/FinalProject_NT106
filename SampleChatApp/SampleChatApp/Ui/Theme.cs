using System.Drawing;
using System.Drawing.Drawing2D;

namespace SampleChatApp.Ui
{
    // Bảng màu tối kiểu Discord + các hàm style dùng chung cho mọi form.
    internal static class Theme
    {
        public static readonly Color Nav = Hex(0x1E1F22);
        public static readonly Color List = Hex(0x2B2D31);
        public static readonly Color Chat = Hex(0x313338);
        public static readonly Color Input = Hex(0x383A40);
        public static readonly Color Hover = Hex(0x35373C);
        public static readonly Color Selected = Hex(0x404249);
        public static readonly Color Text = Hex(0xF2F3F5);
        public static readonly Color Muted = Hex(0xB5BAC1);
        public static readonly Color Faint = Hex(0x949BA4);
        public static readonly Color Accent = Hex(0x5865F2);
        public static readonly Color AccentHover = Hex(0x4752C4);
        public static readonly Color Danger = Hex(0xF23F43);
        public static readonly Color Link = Hex(0x00A8FC);
        public static readonly Color Divider = Hex(0x26282C);

        public static readonly Font Body = new("Segoe UI", 10F);
        public static readonly Font Bold = new("Segoe UI Semibold", 10F);
        public static readonly Font Small = new("Segoe UI", 8.5F);
        public static readonly Font Title = new("Segoe UI Semibold", 13F);
        public static Font Icon(float size) => new("Segoe MDL2 Assets", size);

        // Mã glyph của font Segoe MDL2 Assets (có sẵn Windows 10/11).
        public static class Glyph
        {
            public const string Contact = "\uE77B";
            public const string Message = "\uE8BD";
            public const string People = "\uE716";
            public const string Settings = "\uE713";
            public const string SignOut = "\uE7E8";
            public const string Search = "\uE721";
            public const string AddFriend = "\uE8FA";
            public const string Add = "\uE710";
            public const string Send = "\uE724";
            public const string Phone = "\uE717";
            public const string Video = "\uE714";
            public const string Copy = "\uE8C8";
            public const string Screen = "\uE7F4";
            public const string Document = "\uE8A5";
            public const string Picture = "\uE8B9";
            public const string Download = "\uE896";
            public const string OpenWith = "\uE8A7";
            public const string View = "\uE890";
            public const string Error = "\uE783";
        }

        private static readonly Color[] AvatarPalette =
            { Hex(0x5865F2), Hex(0x3BA55C), Hex(0xFAA61A), Hex(0xED4245), Hex(0xEB459E), Hex(0x00A8FC) };

        public static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        // Hash tự tính (string.GetHashCode đổi giữa các lần chạy) để mỗi người luôn cùng một màu.
        public static Color AvatarColor(string email)
        {
            int h = 0;
            foreach (char c in email.Trim().ToLowerInvariant()) h = (h * 31 + c) & 0x7FFFFFFF;
            return AvatarPalette[h % AvatarPalette.Length];
        }

        public static void DrawAvatar(Graphics g, Rectangle r, string name, string email)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(AvatarColor(email)))
                g.FillEllipse(brush, r);
            string initial = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();
            using var font = new Font("Segoe UI Semibold", Math.Max(8f, r.Height * 0.38f), GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, initial, font, r, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.PreserveGraphicsTranslateTransform); // khung chat cuộn bằng TranslateTransform
        }

        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static GlyphButton IconButton(string glyph, string tooltip, int size = 40)
        {
            var b = new GlyphButton { Glyph = glyph, Size = new Size(size, size) };
            new ToolTip().SetToolTip(b, tooltip);
            return b;
        }

        public static void StylePrimary(Button b) => StyleButton(b, Accent, AccentHover, Color.White);
        public static void StyleSecondary(Button b) => StyleButton(b, Hex(0x4E5058), Hex(0x6D6F78), Color.White);

        private static void StyleButton(Button b, Color back, Color hover, Color fore)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = hover;
            b.FlatAppearance.MouseDownBackColor = hover;
            b.BackColor = back;
            b.ForeColor = fore;
            b.Font = Bold;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
        }

        // Ô nhập phẳng: bỏ viền trắng, đặt vào một panel bo góc cùng vị trí để có khoảng đệm.
        public static Panel StyleInput(TextBox tb, Color? background = null)
        {
            Color bg = background ?? Nav;
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = bg;
            tb.ForeColor = Text;
            tb.Font = new Font("Segoe UI", 11F);

            Control? parent = tb.Parent;
            var host = new RoundedPanel { BackColor = parent?.BackColor ?? Chat, Fill = bg, Radius = 6 };
            host.Bounds = new Rectangle(tb.Left - 4, tb.Top - 6, tb.Width + 8, tb.Height + 12);
            host.Anchor = tb.Anchor;
            if (parent != null)
            {
                int index = parent.Controls.GetChildIndex(tb);
                parent.Controls.Add(host);
                parent.Controls.SetChildIndex(host, index);
            }
            host.Controls.Add(tb);
            host.Padding = new Padding(10, 0, 10, 0);
            tb.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            void Center() { tb.SetBounds(host.Padding.Left, (host.Height - tb.Height) / 2, host.Width - host.Padding.Horizontal, tb.Height); }
            host.Resize += (_, _) => Center();
            Center();
            return host;
        }

        // Áp màu/font cho cả form (đệ quy). Gọi trước khi gắn các style riêng.
        public static void StyleForm(Form form)
        {
            form.BackColor = Chat;
            form.ForeColor = Text;
            StyleChildren(form);
        }

        private static void StyleChildren(Control parent)
        {
            foreach (Control c in parent.Controls.Cast<Control>().ToList())
            {
                switch (c)
                {
                    case LinkLabel link:
                        link.LinkColor = Link;
                        link.ActiveLinkColor = Link;
                        link.Font = Small;
                        break;
                    case Label label:
                        label.ForeColor = Muted;
                        label.BackColor = Color.Transparent;
                        label.Font = label.Font.Bold ? Bold : Body;
                        break;
                    case TextBox tb:
                        StyleInput(tb);
                        break;
                    case Button b:
                        StyleSecondary(b);
                        break;
                    case GroupBox g:
                        // Thẻ nền List không viền: vẽ đè viền trắng mặc định của GroupBox.
                        g.ForeColor = Text;
                        g.Font = Title;
                        g.BackColor = List;
                        g.Paint += (_, e) =>
                        {
                            e.Graphics.Clear(List);
                            TextRenderer.DrawText(e.Graphics, g.Text, Title, new Point(20, 16), Text);
                        };
                        break;
                    case Panel or FlowLayoutPanel or TableLayoutPanel:
                        c.BackColor = parent.BackColor;
                        break;
                }
                if (c is not TextBox) StyleChildren(c);
            }
        }
    }

    // Panel nền bo góc.
    internal class RoundedPanel : Panel
    {
        public Color Fill { get; set; } = Theme.Input;
        public int Radius { get; set; } = 8;

        public RoundedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Theme.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Radius);
            using var brush = new SolidBrush(Fill);
            e.Graphics.FillPath(brush, path);
        }
    }

    // Nút icon vẽ bằng glyph font: màu xám sáng, rê chuột sáng lên trên nền bo góc.
    internal class GlyphButton : Control
    {
        private bool hover;
        public string Glyph { get; set; } = "";
        public bool Circle { get; set; }
        public bool Active { get; set; }
        public Color? FillColor { get; set; }   // nền cố định (vd nút gửi màu accent)
        public float GlyphSize { get; set; } = 14F;

        public GlyphButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color? back = FillColor ?? (Active ? Theme.Selected : hover && Enabled ? Theme.Hover : null);
            if (back is Color b)
            {
                using var brush = new SolidBrush(hover && FillColor != null && Enabled ? ControlPaint.Light(b, 0.15f) : b);
                if (Circle) g.FillEllipse(brush, r);
                else { using var path = Theme.Rounded(r, 8); g.FillPath(brush, path); }
            }
            Color fore = !Enabled ? Theme.Faint : FillColor != null || hover || Active ? Theme.Text : Theme.Muted;
            using var font = Theme.Icon(GlyphSize);
            TextRenderer.DrawText(g, Glyph, font, ClientRectangle, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
