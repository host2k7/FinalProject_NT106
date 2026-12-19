using System.Diagnostics;
using Mammoth;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SampleChatApp.Ui
{
    // Cửa sổ xem PDF / Word (.docx) / ảnh ngay trong app bằng WebView2.
    internal static class DocumentViewer
    {
        private static readonly string PreviewRoot = Path.Combine(Path.GetTempPath(), "ChatAppPreview");
        private static readonly string WebViewRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChatApp", "WebView2");

        // Mỗi tiến trình một thư mục riêng: hai client cùng máy không tranh khóa file của nhau.
        internal static readonly string PreviewDir = Path.Combine(PreviewRoot, Environment.ProcessId.ToString());
        private static readonly string WebViewDir = Path.Combine(WebViewRoot, Environment.ProcessId.ToString());

        private const string DocxCss =
            "body{margin:0;background:#313338;color:#F2F3F5;font:15px/1.6 'Segoe UI',sans-serif}" +
            "article{max-width:820px;margin:24px auto;padding:40px 48px;background:#2B2D31;border-radius:8px}" +
            "h1,h2,h3{color:#fff}a{color:#00A8FC}img{max-width:100%}" +
            "table{border-collapse:collapse}td,th{border:1px solid #4E5058;padding:4px 10px}td p,th p{margin:0}";

        // fetchLocalPath: tải file về thư mục tạm, trả đường dẫn; otherAction: Lưu / Mở bằng app khác.
        public static void Show(IWin32Window owner, ChatFile file, Func<Task<string>> fetchLocalPath, Action<FileAction> otherAction)
        {
            var form = new Form
            {
                Text = file.Name,
                Size = new Size(960, 720),
                MinimumSize = new Size(480, 360),
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Theme.Chat,
                ShowIcon = false
            };

            var bar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Theme.List, Padding = new Padding(16, 10, 12, 10) };
            var title = new Label
            {
                Text = $"{file.Name}  ·  {ChatFormat.Size(file.Size)}",
                Dock = DockStyle.Fill,
                ForeColor = Theme.Text,
                Font = Theme.Bold,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            var openButton = new Button { Text = "Mở bằng ứng dụng khác", Dock = DockStyle.Right, Width = 210 };
            var saveButton = new Button { Text = "Lưu…", Dock = DockStyle.Right, Width = 80 };
            Theme.StyleSecondary(openButton);
            Theme.StylePrimary(saveButton);
            openButton.Click += (_, _) => otherAction(FileAction.Open);
            saveButton.Click += (_, _) => otherAction(FileAction.Save);
            bar.Controls.Add(title);
            bar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.List });
            bar.Controls.Add(saveButton);
            bar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.List });
            bar.Controls.Add(openButton);

            var status = new Label
            {
                Text = "Đang tải…",
                Dock = DockStyle.Fill,
                ForeColor = Theme.Muted,
                Font = Theme.Body,
                TextAlign = ContentAlignment.MiddleCenter
            };
            var web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Chat, Visible = false };

            form.Controls.Add(web);
            form.Controls.Add(status);
            form.Controls.Add(bar);
            form.Load += async (_, _) => await LoadAsync(file, fetchLocalPath, web, status);
            form.Show(owner);
        }

        private static async Task LoadAsync(ChatFile file, Func<Task<string>> fetchLocalPath, WebView2 web, Label status)
        {
            try
            {
                string path = await fetchLocalPath();
                bool isWord = ChatFormat.Kind(file.Name) == FileKind.Word;
                string target = isWord ? await Task.Run(() => DocxToHtml(path)) : path;

                var env = await CoreWebView2Environment.CreateAsync(null, WebViewDir);
                await web.EnsureCoreWebView2Async(env);
                if (web.IsDisposed) return;

                CoreWebView2 core = web.CoreWebView2;
                core.Settings.IsScriptEnabled = !isWord; // HTML chuyển từ .docx không cần script
                Uri targetUri = new(target);
                // Chỉ hiện đúng file này; link trong tài liệu mở bằng trình duyệt ngoài.
                core.NavigationStarting += (_, e) =>
                {
                    if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? u) &&
                        u.GetLeftPart(UriPartial.Query) == targetUri.GetLeftPart(UriPartial.Query)) return;
                    e.Cancel = true;
                    OpenExternalLink(e.Uri);
                };
                core.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternalLink(e.Uri); };
                core.Navigate(targetUri.AbsoluteUri);
                web.Visible = true;
                status.Visible = false;
            }
            catch (WebView2RuntimeNotFoundException)
            {
                ShowError(status, "Máy chưa cài Microsoft Edge WebView2 Runtime nên không xem trước được.\n" +
                                  "Hãy dùng \"Mở bằng ứng dụng khác\" hoặc \"Lưu…\".");
            }
            catch (Exception ex)
            {
                ShowError(status, "Không xem trước được file này: " + ex.Message +
                                  "\nHãy dùng \"Mở bằng ứng dụng khác\" hoặc \"Lưu…\".");
            }
        }


        private static void ShowError(Label status, string message)
        {
            if (status.IsDisposed) return;
            status.Text = message;
            status.ForeColor = Theme.Danger;
            status.Visible = true;
        }

        private static string DocxToHtml(string docxPath)
        {
            string body = new DocumentConverter().ConvertToHtml(docxPath).Value;
            string htmlPath = docxPath + ".html";
            File.WriteAllText(htmlPath,
                $"<!doctype html><html><head><meta charset=\"utf-8\"><style>{DocxCss}</style></head>" +
                $"<body><article>{body}</article></body></html>");
            return htmlPath;
        }

        private static void OpenExternalLink(string uri)
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out Uri? u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
                Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
        }

        // Gọi khi app khởi động: xóa thư mục của tiến trình đã thoát; khi thoát: xóa thư mục của mình.
        public static void CleanupStale()
        {
            foreach (string root in new[] { PreviewRoot, WebViewRoot })
            {
                if (!Directory.Exists(root)) continue;
                foreach (string dir in Directory.GetDirectories(root))
                    if (int.TryParse(Path.GetFileName(dir), out int pid) && !IsRunning(pid))
                        TryDelete(dir);
            }
        }

        public static void CleanupOwn()
        {
            TryDelete(PreviewDir);
            TryDelete(WebViewDir); // có thể còn bị trình duyệt WebView2 giữ; lần mở sau CleanupStale dọn tiếp
        }

        private static bool IsRunning(int pid)
        {
            try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
            catch (ArgumentException) { return false; }
        }

        private static void TryDelete(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
