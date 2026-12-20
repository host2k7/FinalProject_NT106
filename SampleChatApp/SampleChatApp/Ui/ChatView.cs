using System.Drawing.Drawing2D;

namespace SampleChatApp.Ui
{
    internal sealed record ChatFile(string FileId, string Name, long Size);

    internal enum FileAction { View, Open, Save }

    // Thẻ "đang gửi" hiện trong khung chat trong lúc upload.
    internal sealed class PendingUpload
    {
        private readonly ChatView owner;
        internal string Name { get; }
        internal long Size { get; }
        internal long Sent { get; private set; }
        internal string? Error { get; private set; }

        internal PendingUpload(ChatView owner, string name, long size)
        {
            this.owner = owner;
            Name = name;
            Size = size;
        }

        public void Report(long sent) { Sent = sent; owner.Invalidate(); }
        public void Fail(string message) { Error = message; owner.Invalidate(); }
        public void Remove() => owner.RemovePending(this);
    }

    // Khung chat vẽ tay: nhóm tin theo người gửi, dải ngày, ảnh inline, thẻ file, thẻ đang gửi.
    internal sealed class ChatView : UserControl
    {
        private const int ImageMaxW = 320, ImageMaxH = 240;
        private const long AutoLoadLimit = 10L * 1024 * 1024;
        private const int AvatarX = 16, AvatarSize = 40, ContentX = 72, RightPad = 24;
        private const int GroupGap = 16, LineGap = 2, HeaderH = 22, CardW = 380, CardH = 64;
        private static readonly Size Placeholder = new(240, 160);

        private const TextFormatFlags TextFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;
        private const TextFormatFlags LineFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis |
            TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;

        private const TextFormatFlags MeasureFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private sealed class Entry
        {
            public string? Divider;
            public string Sender = "";
            public DateTime Utc;
            public string Text = "";
            public ChatFile? File;
            public PendingUpload? Pending;
            public bool Header;
            public int Top;
            public Rectangle Body;
            public readonly List<(Rectangle Rect, FileAction Action)> Links = new();
        }

        private readonly List<Entry> entries = new();
        private readonly Dictionary<string, Image> thumbs = new();
        private readonly HashSet<string> loading = new();
        private readonly HashSet<string> failed = new();
        private static readonly SemaphoreSlim downloadGate = new(3);
        private readonly ContextMenuStrip textMenu = new();
        private string? lastSender;
        private DateTime? lastUtc;
        private int session; // tăng mỗi lần Clear(): ảnh tải xong muộn của cuộc trò chuyện cũ không làm cuộn/vẽ lại
        private Entry? menuEntry;
        private bool stickToBottom = true; // chỉ đổi khi người dùng tự cuộn

        public Func<string, string> DisplayName { get; set; } = e => e;
        public Func<CredentialsPayload> Creds { get; set; } = () => new CredentialsPayload();
        public string EmptyText { get; set; } = "";
        public event Action<ChatFile, FileAction>? FileActionRequested;

        public ChatView()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AutoScroll = true;
            BackColor = Theme.Chat;
            ForeColor = Theme.Text;
            AccessibleName = "Khung chat";
            textMenu.Items.Add("Sao chép", null, (_, _) =>
            {
                if (menuEntry != null) Clipboard.SetText(menuEntry.Text);
            });
        }

        public void Clear()
        {
            session++;
            stickToBottom = true;
            entries.Clear();
            lastSender = null;
            lastUtc = null;
            Relayout();
        }

        public void AddMessage(string senderEmail, DateTime sentAtUtc, string text) =>
            Append(new Entry { Sender = senderEmail, Utc = sentAtUtc, Text = text });

        public void AddFile(string senderEmail, DateTime sentAtUtc, ChatFile file)
        {
            Append(new Entry { Sender = senderEmail, Utc = sentAtUtc, Text = file.Name, File = file });
            if (WantsInline(file)) LoadImage(file);
        }

        public PendingUpload AddPendingUpload(string fileName, long size)
        {
            var pending = new PendingUpload(this, fileName, size);
            entries.Add(new Entry { Pending = pending, Text = fileName });
            Relayout();
            return pending;
        }

        internal void RemovePending(PendingUpload pending)
        {
            entries.RemoveAll(e => e.Pending == pending);
            Relayout();
        }

        public void ScrollToBottomIfPinned() => Relayout();

        private void Append(Entry e)
        {
            if (lastUtc is not DateTime prev || prev.ToLocalTime().Date != e.Utc.ToLocalTime().Date)
                entries.Add(new Entry { Divider = ChatFormat.DayDivider(e.Utc, DateTime.Now) });
            e.Header = ChatFormat.StartsNewGroup(lastSender, lastUtc, e.Sender, e.Utc);
            lastSender = e.Sender;
            lastUtc = e.Utc;
            entries.Add(e);
            Relayout();
        }

        private bool WantsInline(ChatFile f) =>
            ChatFormat.Kind(f.Name) == FileKind.Image && f.Size <= AutoLoadLimit && !failed.Contains(f.FileId);

        private bool IsPinned =>
            AutoScrollMinSize.Height <= ClientSize.Height ||
            -AutoScrollPosition.Y + ClientSize.Height >= AutoScrollMinSize.Height - 8;

        // Bề rộng luôn tính như đã có thanh cuộn, để chữ không ngắt dòng lại khi thanh cuộn hiện/ẩn.
        private int LayoutWidth =>
            ClientSize.Width - (VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth);

        private void Relayout()
        {
            int contentW = Math.Max(120, LayoutWidth - ContentX - RightPad);
            int y = 8;
            bool first = true;
            foreach (Entry e in entries)
            {
                e.Links.Clear();
                if (e.Divider != null)
                {
                    y += first ? 0 : GroupGap;
                    e.Top = y;
                    e.Body = new Rectangle(AvatarX, y, LayoutWidth - AvatarX - RightPad, 20);
                    y = e.Body.Bottom;
                    first = false;
                    continue;
                }

                y += e.Pending != null || e.Header ? GroupGap : LineGap;
                e.Top = y;
                int bodyY = e.Header ? y + HeaderH : y;
                Size size;
                if (e.Pending != null || (e.File != null && !WantsInline(e.File)))
                    size = new Size(Math.Min(CardW, contentW), CardH);
                else if (e.File != null)
                    size = thumbs.TryGetValue(e.File.FileId, out Image? img) ? img.Size : Placeholder;
                else
                    size = new Size(contentW, TextRenderer.MeasureText(e.Text, Theme.Body,
                        new Size(contentW, int.MaxValue), TextFlags).Height);
                e.Body = new Rectangle(ContentX, bodyY, size.Width, size.Height);
                if (e.File != null && !WantsInline(e.File)) LayoutLinks(e);
                y = Math.Max(e.Body.Bottom, e.Header ? y + AvatarSize : 0);
                first = false;
            }

            int total = y + 16;
            AutoScrollMinSize = new Size(0, total);
            if (stickToBottom)
                AutoScrollPosition = new Point(0, total);
            Invalidate();
        }

        // Các link Xem / Mở / Lưu ở dòng thứ hai của thẻ file.
        private static void LayoutLinks(Entry e)
        {
            ChatFile f = e.File!;
            int x = e.Body.X + 52 + TextRenderer.MeasureText(ChatFormat.Size(f.Size), Theme.Small, Size.Empty, MeasureFlags).Width + 12;
            int y = e.Body.Y + 36;
            var actions = ChatFormat.CanPreview(f.Name)
                ? new[] { FileAction.View, FileAction.Open, FileAction.Save }
                : new[] { FileAction.Open, FileAction.Save };
            foreach (FileAction a in actions)
            {
                Size s = TextRenderer.MeasureText(LinkText(a), Theme.Small, Size.Empty, MeasureFlags);
                e.Links.Add((new Rectangle(x, y, s.Width, s.Height + 2), a));
                x += s.Width + 14;
            }
        }

        private static string LinkText(FileAction a) => a switch
        {
            FileAction.View => "Xem",
            FileAction.Open => "Mở",
            _ => "Lưu"
        };

        private async void LoadImage(ChatFile f)
        {
            if (thumbs.ContainsKey(f.FileId) || !loading.Add(f.FileId)) return;
            int startedIn = session;
            CredentialsPayload creds = Creds();
            Image? thumb = null;
            try
            {
                thumb = await Task.Run(async () =>
                {
                    await downloadGate.WaitAsync();
                    try
                    {
                        using var ms = new MemoryStream();
                        ServerApi.DownloadFile(creds, f.FileId, ms);
                        ms.Position = 0;
                        using var full = Image.FromStream(ms);
                        return MakeThumb(full);
                    }
                    finally { downloadGate.Release(); }
                });
            }
            catch { /* tải/giải mã lỗi → hiện thẻ file thay vì ảnh */ }

            loading.Remove(f.FileId);
            if (IsDisposed) { thumb?.Dispose(); return; }
            if (thumb != null) thumbs[f.FileId] = thumb;
            else failed.Add(f.FileId);
            if (startedIn == session) Relayout();
        }

        private static Image MakeThumb(Image full)
        {
            double scale = Math.Min(1.0, Math.Min((double)ImageMaxW / full.Width, (double)ImageMaxH / full.Height));
            var size = new Size(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)));
            var bmp = new Bitmap(size.Width, size.Height);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, new Rectangle(Point.Empty, size));
            return bmp;
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            Graphics g = pe.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (entries.Count == 0)
            {
                TextRenderer.DrawText(g, EmptyText, Theme.Body, ClientRectangle, Theme.Faint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }

            int scrollY = -AutoScrollPosition.Y;
            g.TranslateTransform(0, -scrollY);
            int viewTop = scrollY + pe.ClipRectangle.Top, viewBottom = scrollY + pe.ClipRectangle.Bottom;
            foreach (Entry e in entries)
            {
                if (e.Body.Bottom < viewTop - 4 || e.Top > viewBottom) continue;
                if (e.Divider != null) DrawDivider(g, e);
                else
                {
                    if (e.Header) DrawHeader(g, e);
                    if (e.Pending != null) DrawPending(g, e);
                    else if (e.File == null)
                        TextRenderer.DrawText(g, e.Text, Theme.Body, e.Body, Theme.Text, TextFlags);
                    else if (WantsInline(e.File)) DrawImage(g, e);
                    else DrawFileCard(g, e);
                }
            }
        }

        private static void DrawDivider(Graphics g, Entry e)
        {
            Size s = TextRenderer.MeasureText(e.Divider, Theme.Small);
            int mid = e.Body.Y + e.Body.Height / 2;
            int textX = e.Body.X + (e.Body.Width - s.Width) / 2;
            using var pen = new Pen(Theme.Selected);
            g.DrawLine(pen, e.Body.X, mid, textX - 8, mid);
            g.DrawLine(pen, textX + s.Width + 8, mid, e.Body.Right, mid);
            TextRenderer.DrawText(g, e.Divider, Theme.Small, new Point(textX, mid - s.Height / 2), Theme.Faint,
                TextFormatFlags.PreserveGraphicsTranslateTransform);
        }

        private void DrawHeader(Graphics g, Entry e)
        {
            string name = DisplayName(e.Sender);
            Theme.DrawAvatar(g, new Rectangle(AvatarX, e.Top, AvatarSize, AvatarSize), name, e.Sender);
            Size nameSize = TextRenderer.MeasureText(name, Theme.Bold, Size.Empty, MeasureFlags);
            TextRenderer.DrawText(g, name, Theme.Bold, new Point(ContentX, e.Top), Theme.Text, LineFlags);
            string time = e.Utc.ToLocalTime().ToString("HH:mm");
            TextRenderer.DrawText(g, time, Theme.Small, new Point(ContentX + nameSize.Width + 8, e.Top + 3),
                Theme.Faint, LineFlags);
        }

        private void DrawImage(Graphics g, Entry e)
        {
            if (thumbs.TryGetValue(e.File!.FileId, out Image? img))
            {
                using GraphicsPath clip = Theme.Rounded(e.Body, 8);
                g.SetClip(clip, CombineMode.Intersect);
                g.DrawImage(img, e.Body);
                g.ResetClip();
                return;
            }
            using (GraphicsPath box = Theme.Rounded(e.Body, 8))
            using (var fill = new SolidBrush(Theme.Input))
                g.FillPath(fill, box);
            TextRenderer.DrawText(g, "Đang tải ảnh…", Theme.Small, e.Body, Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }

        private void DrawCard(Graphics g, Rectangle r, string glyph, Color glyphColor)
        {
            using (GraphicsPath box = Theme.Rounded(r, 8))
            using (var fill = new SolidBrush(Theme.List))
            using (var border = new Pen(Theme.Divider))
            {
                g.FillPath(fill, box);
                g.DrawPath(border, box);
            }
            using Font icon = Theme.Icon(20F);
            TextRenderer.DrawText(g, glyph, icon, new Rectangle(r.X + 8, r.Y, 40, r.Height), glyphColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }

        private void DrawFileCard(Graphics g, Entry e)
        {
            ChatFile f = e.File!;
            Rectangle r = e.Body;
            DrawCard(g, r, ChatFormat.Kind(f.Name) == FileKind.Image ? Theme.Glyph.Picture : Theme.Glyph.Document, Theme.Accent);
            TextRenderer.DrawText(g, f.Name, Theme.Bold, new Rectangle(r.X + 52, r.Y + 12, r.Width - 64, 20), Theme.Text, LineFlags);
            TextRenderer.DrawText(g, ChatFormat.Size(f.Size), Theme.Small, new Point(r.X + 52, r.Y + 36), Theme.Faint, LineFlags);
            foreach (var (rect, action) in e.Links)
                TextRenderer.DrawText(g, LinkText(action), Theme.Small, rect.Location, Theme.Link, LineFlags);
        }

        private void DrawPending(Graphics g, Entry e)
        {
            PendingUpload p = e.Pending!;
            Rectangle r = e.Body;
            DrawCard(g, r, p.Error != null ? Theme.Glyph.Error : Theme.Glyph.Document, p.Error != null ? Theme.Danger : Theme.Faint);
            TextRenderer.DrawText(g, p.Name, Theme.Bold, new Rectangle(r.X + 52, r.Y + 10, r.Width - 64, 20), Theme.Text, LineFlags);
            if (p.Error != null)
            {
                TextRenderer.DrawText(g, p.Error + " (bấm để đóng)", Theme.Small,
                    new Rectangle(r.X + 52, r.Y + 36, r.Width - 64, 18), Theme.Danger, LineFlags);
                return;
            }
            int percent = p.Size > 0 ? (int)(p.Sent * 100 / p.Size) : 0;
            TextRenderer.DrawText(g, $"Đang gửi… {percent}% · {ChatFormat.Size(p.Size)}", Theme.Small,
                new Point(r.X + 52, r.Y + 32), Theme.Faint, LineFlags);
            var track = new Rectangle(r.X + 52, r.Bottom - 14, r.Width - 64, 4);
            using var trackBrush = new SolidBrush(Theme.Selected);
            using var barBrush = new SolidBrush(Theme.Accent);
            g.FillRectangle(trackBrush, track);
            g.FillRectangle(barBrush, track with { Width = track.Width * percent / 100 });
        }

        // Tìm entry/link dưới con trỏ (tọa độ nội dung, đã cộng phần cuộn).
        private (Entry? Entry, FileAction? Action) HitTest(Point client)
        {
            var p = new Point(client.X, client.Y - AutoScrollPosition.Y);
            foreach (Entry e in entries)
            {
                foreach (var (rect, action) in e.Links)
                    if (rect.Contains(p)) return (e, action);
                if (e.Divider == null && e.Body.Contains(p)) return (e, null);
            }
            return (null, null);
        }

        private bool IsClickable(Entry? e, FileAction? action) =>
            action != null ||
            (e?.File != null && WantsInline(e.File) && thumbs.ContainsKey(e.File.FileId)) ||
            e?.Pending?.Error != null;

        protected override void OnMouseMove(MouseEventArgs me)
        {
            base.OnMouseMove(me);
            var (e, action) = HitTest(me.Location);
            Cursor = IsClickable(e, action) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs me)
        {
            base.OnMouseClick(me);
            var (e, action) = HitTest(me.Location);
            if (e == null) return;
            if (me.Button == MouseButtons.Right && e.File == null && e.Pending == null)
            {
                menuEntry = e;
                textMenu.Show(this, me.Location);
                return;
            }
            if (me.Button != MouseButtons.Left || !IsClickable(e, action)) return;
            if (e.Pending != null) e.Pending.Remove();
            else FileActionRequested?.Invoke(e.File!, action ?? FileAction.View);
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            stickToBottom = IsPinned;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            stickToBottom = IsPinned;
            Invalidate();
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            Relayout();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Image img in thumbs.Values) img.Dispose();
                thumbs.Clear();
                textMenu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
