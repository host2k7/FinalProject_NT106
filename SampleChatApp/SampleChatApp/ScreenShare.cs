using ChatProtocol;
using SampleChatApp.Ui;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net.Sockets;
using System.Text;

namespace SampleChatApp
{
    // Kết nối riêng tới server cho chia sẻ màn hình (xem Server.Screen.cs).
    internal sealed class ScreenConnection : IDisposable
    {
        private readonly TcpClient client;
        public Stream Stream { get; }
        public string Response { get; }

        private sealed class ScreenPayload : CredentialsPayload
        {
            public int ConversationId { get; set; }
            public string Role { get; set; } = "";
        }

        private ScreenConnection(TcpClient client, Stream stream, string response)
        {
            this.client = client;
            Stream = stream;
            Response = response;
        }

        // role: "share" hoặc "view". Response: OK | OK|<người chia sẻ> | ERR|...
        public static ScreenConnection Open(CredentialsPayload creds, int conversationId, string role)
        {
            var client = new TcpClient();
            try
            {
                client.Connect(ServerApi.Host, ServerApi.Port);
                Stream stream = ServerApi.Secure(client.GetStream(), SecureChannel.MediaPreface);
                string line = "SCREEN|" + ServerApi.EncodePayload(new ScreenPayload
                {
                    Email = creds.Email, Password = creds.Password,
                    ConversationId = conversationId, Role = role
                }) + "\n";
                stream.Write(Encoding.UTF8.GetBytes(line));
                return new ScreenConnection(client, stream, FileFraming.ReadHeaderLine(stream) ?? "ERR|NO_RESPONSE");
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        public void Dispose() => client.Dispose();
    }

    // Chụp màn hình chính ~5 khung/giây, thu nhỏ tối đa 1280px ngang, gửi JPEG.
    internal sealed class ScreenSharer : IDisposable
    {
        private const int MaxWidth = 1280;
        private const int FrameIntervalMs = 200;
        private const long JpegQuality = 60L;

        private readonly ScreenConnection connection;
        private volatile bool stopped;

        public int ConversationId { get; }
        public event Action? Stopped; // chạy trên luồng nền

        public ScreenSharer(ScreenConnection connection, int conversationId)
        {
            this.connection = connection;
            ConversationId = conversationId;
            new Thread(Run) { IsBackground = true, Name = "ScreenSharer" }.Start();
        }

        private void Run()
        {
            try
            {
                var timer = new Stopwatch();
                while (!stopped)
                {
                    timer.Restart();
                    ScreenFraming.WriteFrame(connection.Stream, CaptureJpeg());
                    int wait = FrameIntervalMs - (int)timer.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep(wait);
                }
            }
            catch { /* mất kết nối hoặc đã Dispose */ }
            finally
            {
                connection.Dispose();
                Stopped?.Invoke();
            }
        }

        internal static byte[] CaptureJpeg()
        {
            Rectangle bounds = Screen.PrimaryScreen!.Bounds;
            using var full = new Bitmap(bounds.Width, bounds.Height);
            using (Graphics g = Graphics.FromImage(full))
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);

            double scale = Math.Min(1.0, (double)MaxWidth / bounds.Width);
            using var small = new Bitmap(full, (int)(bounds.Width * scale), (int)(bounds.Height * scale));
            ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var options = new EncoderParameters(1);
            options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, JpegQuality);
            using var ms = new MemoryStream();
            small.Save(ms, jpeg, options);
            return ms.ToArray();
        }

        public void Dispose()
        {
            stopped = true;
            connection.Dispose(); // cắt ngang lần gửi đang chờ
        }
    }

    // Cửa sổ xem màn hình người khác; tự báo khi người chia sẻ dừng.
    internal sealed class ScreenViewerForm : Form
    {
        private readonly ScreenConnection connection;
        private readonly PictureBox picture = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
        private readonly Label status = new()
        {
            Dock = DockStyle.Bottom, Height = 32, TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Theme.Nav, ForeColor = Theme.Muted, Font = Theme.Body, Text = "Đang chờ hình ảnh…"
        };

        public ScreenViewerForm(ScreenConnection connection, string sharerName, string conversationTitle)
        {
            this.connection = connection;
            Text = $"{sharerName} đang chia sẻ màn hình – {conversationTitle}";
            BackColor = Color.Black;
            Size = new Size(1024, 640);
            StartPosition = FormStartPosition.CenterParent;
            Controls.Add(picture);
            Controls.Add(status);
            FormClosed += (_, _) => { connection.Dispose(); picture.Image?.Dispose(); };
            new Thread(ReceiveFrames) { IsBackground = true, Name = "ScreenViewer" }.Start();
        }

        private void ReceiveFrames()
        {
            try
            {
                byte[]? frame;
                while ((frame = ScreenFraming.ReadFrame(connection.Stream)) != null)
                {
                    Bitmap image;
                    using (var ms = new MemoryStream(frame))
                    using (Image decoded = Image.FromStream(ms))
                        image = new Bitmap(decoded);
                    if (!TryUi(() => ShowFrame(image))) { image.Dispose(); return; }
                }
            }
            catch { /* server đóng kết nối hoặc người xem đóng cửa sổ */ }
            TryUi(() =>
            {
                status.Text = "Đã dừng chia sẻ màn hình.";
                status.Visible = true;
            });
        }

        private void ShowFrame(Bitmap image)
        {
            Image? old = picture.Image;
            picture.Image = image;
            old?.Dispose();
            status.Visible = false;
        }

        private bool TryUi(Action action)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return false;
                BeginInvoke(action);
                return true;
            }
            catch (InvalidOperationException) { return false; } // cửa sổ vừa đóng
        }
    }
}
