using ChatProtocol;
using SampleChatApp.Ui;
using System.Drawing;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SampleChatApp
{
    public partial class Start : Form
    {
        public Start()
        {
            InitializeComponent();
            ApplyStyle();
            forpasslink.LinkClicked += (_, _) =>
            {
                using var dialog = new ForgotPasswordForm(emailtxtbox.Text.Trim());
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    emailtxtbox.Text = dialog.AccountEmail;
                    passtxtbox.Clear();
                    passtxtbox.Focus();
                }
            };
        }

        private void ApplyStyle()
        {
            Text = "Discord Clone";
            Theme.StyleForm(this);
            loginform.Text = "Chào mừng trở lại!";
            regisform.Text = "Tạo tài khoản";
            loginformbtn.Text = "Đăng nhập";
            regisformbtn.Text = "Đăng ký";
            loginbtn.Text = "Đăng nhập";
            regisbtn.Text = "Đăng ký";
            forpasslink.Text = "Quên mật khẩu?";
            label8.Text = "Mật khẩu:";
            label1.Text = "Mật khẩu:";
            label3.Text = "Nhập lại mật khẩu:";
            Theme.StylePrimary(loginbtn);
            Theme.StylePrimary(regisbtn);
            foreach (TextBox pass in new[] { passtxtbox, pass_regis_txt, confirmpasstxt })
                pass.UseSystemPasswordChar = true;
            AcceptButton = loginbtn;
            SelectTab(login: true);
        }

        // Hai nút trên cùng hoạt động như tab: tab đang chọn màu accent.
        private void SelectTab(bool login)
        {
            if (login) Theme.StylePrimary(loginformbtn); else Theme.StyleSecondary(loginformbtn);
            if (login) Theme.StyleSecondary(regisformbtn); else Theme.StylePrimary(regisformbtn);
            AcceptButton = login ? loginbtn : regisbtn;
        }

        private void loginformbtn_Click(object sender, EventArgs e)
        {
            loginform.Show();
            loginform.BringToFront();
            SelectTab(login: true);
        }

        private void regisformbtn_Click(object sender, EventArgs e)
        {
            regisform.Show();
            regisform.BringToFront();
            SelectTab(login: false);
        }

        // Check password
        public bool Checkpass(string password, string confirmpassword)
        {
            if (password.IsWhiteSpace()) return false;
            if (password != confirmpassword) return false;
            return true;
        }

        //Check email
        public bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return false;

            // Chuỗi Regex chuẩn để kiểm tra cấu trúc Email cơ bản
            string pattern = @"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$";

            return Regex.IsMatch(email, pattern);
        }

        private void AllClear()
        {
            name_regis_txt.Clear();
            email_regis_txt.Clear();
            pass_regis_txt.Clear();
            nametag_regis_txt.Clear();
            confirmpasstxt.Clear();
            username_regis_txt.Clear();
            emailtxtbox.Clear();
            passtxtbox.Clear();
        }

        public void LoginCheck(string email, string pass_login)
        {
            try
            {
                string response = ServerApi.Send("LOGIN", new CredentialsPayload
                {
                    Email = email,
                    Password = pass_login
                });

                if (response == "OK|LOGIN")
                {
                    AllClear();
                    MessageBox.Show("Login Successfully!");
                    Main mainmenu = new Main(this, email, pass_login);
                    this.Hide();
                    mainmenu.ShowDialog();
                }
                else if (response == "ERR|INVALID_CREDENTIALS")
                    MessageBox.Show("Email hoặc mật khẩu không chính xác.");
                else
                    MessageBox.Show("Server không xử lý được yêu cầu đăng nhập: " + response);
            }
            catch
            {
                MessageBox.Show("Không kết nối được tới server. Hãy kiểm tra IP public, cổng 9999 và trạng thái server.");
            }
        }

        private void regisbtn_Click(object sender, EventArgs e)
        {
            // hovaten email password username nametag
            string hovaten_regis = name_regis_txt.Text.Trim();
            string email_regis = email_regis_txt.Text.Trim();
            string password_regis = pass_regis_txt.Text.Trim();
            string username_regis = username_regis_txt.Text.Trim();
            string nametag_regis = nametag_regis_txt.Text.Trim();
            string confirm_pass_regis = confirmpasstxt.Text.Trim();

            if (IsValidEmail(email_regis) && Checkpass(password_regis, confirm_pass_regis))
            {
                try
                {
                    string response = ServerApi.Send("REGISTER", new RegistrationPayload
                    {
                        FullName = hovaten_regis,
                        Email = email_regis,
                        Password = password_regis,
                        Username = username_regis,
                        Nametag = nametag_regis
                    });

                    if (response == "OK|REGISTERED")
                    {
                        AllClear();
                        MessageBox.Show("Registration Successfully");
                    }
                    else if (response == "ERR|ALREADY_USED")
                    {
                        MessageBox.Show("Email, username hoặc nametag đã được sử dụng.");
                    }
                    else
                    {
                        MessageBox.Show("Server không tạo được tài khoản: " + response,
                            "Lỗi đăng ký", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                catch
                {
                    MessageBox.Show("Không kết nối được tới server. Hãy kiểm tra IP public, cổng 9999 và trạng thái server.",
                        "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            else
            {
                MessageBox.Show("Invalid Email or Invalid Password");
            }

        }

        private void loginbtn_Click(object sender, EventArgs e)
        {
            string email_login = emailtxtbox.Text.Trim();
            string pass_login = passtxtbox.Text.Trim();
            if (IsValidEmail(email_login) || email_login == "admin")
            {
                LoginCheck(email_login, pass_login);
            }
            else
            {
                MessageBox.Show("Invalid Email!");
            }
        }

        private void Start_Load(object sender, EventArgs e)
        {

        }
    }

    // IP server: đặt biến môi trường CHATAPP_HOST (vd IP public của máy ảo), mặc định chạy local.
    internal static class ServerApi
    {
        internal static readonly string Host =
            Environment.GetEnvironmentVariable("CHATAPP_HOST") is { Length: > 0 } h ? h : "127.0.0.1";
        internal const int Port = 9999;

        // Bắt tay RSA rồi trả về stream tự mã hóa/giải mã (Server/SecureChannel.cs).
        internal static Stream Secure(Stream raw, string preface = SecureChannel.AppPreface) =>
            SecureChannel.ConnectAsClient(raw,
                Environment.GetEnvironmentVariable("CHATAPP_SERVER_KEY_SHA256") ?? "", preface);

        // Kết nối riêng: header FILE_UP -> chờ READY -> gửi byte thô -> trả dòng kết quả của server.
        internal static string UploadFile(CredentialsPayload creds, int conversationId, string path, IProgress<long>? progress)
        {
            var info = new FileInfo(path);
            using var client = new TcpClient();
            client.Connect(Host, Port);
            using Stream stream = Secure(client.GetStream());

            WriteRawLine(stream, "FILE_UP|" + EncodePayload(new FileUploadPayload
            {
                Email = creds.Email,
                Password = creds.Password,
                ConversationId = conversationId,
                FileName = info.Name,
                Size = info.Length
            }));
            string ready = FileFraming.ReadHeaderLine(stream) ?? "ERR|NO_RESPONSE";
            if (ready != "READY") return ready;

            using (var fs = info.OpenRead())
                FileFraming.CopyExactly(fs, stream, info.Length, n => progress?.Report(n));
            return FileFraming.ReadHeaderLine(stream) ?? "ERR|NO_RESPONSE";
        }

        // FILE_GET -> OK|<size> + byte thô. Lỗi server -> InvalidOperationException(dòng lỗi).
        internal static long DownloadFile(CredentialsPayload creds, string fileId, Stream destination)
        {
            using var client = new TcpClient();
            client.Connect(Host, Port);
            using Stream stream = Secure(client.GetStream());

            WriteRawLine(stream, "FILE_GET|" + EncodePayload(new FileDownloadPayload
            {
                Email = creds.Email,
                Password = creds.Password,
                FileId = fileId
            }));
            string header = FileFraming.ReadHeaderLine(stream) ?? "ERR|NO_RESPONSE";
            if (!header.StartsWith("OK|", StringComparison.Ordinal) || !long.TryParse(header.AsSpan(3), out long size))
                throw new InvalidOperationException(header);

            FileFraming.CopyExactly(stream, destination, size);
            return size;
        }

        private static void WriteRawLine(Stream stream, string line)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
            stream.Write(bytes, 0, bytes.Length);
        }

        internal static string EncodePayload(object value) =>
            Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(value, value.GetType()));

        internal static T DecodeData<T>(string response)
        {
            if (!response.StartsWith("DATA|", StringComparison.Ordinal))
                throw new InvalidDataException("Server không trả dữ liệu hợp lệ: " + response);

            byte[] json = Convert.FromBase64String(response[5..]);
            return JsonSerializer.Deserialize<T>(json)
                ?? throw new InvalidDataException("Server trả dữ liệu rỗng.");
        }

        internal static string Send(string command, object payload)
        {
            using var client = new TcpClient();
            client.Connect(Host, Port);
            using Stream stream = Secure(client.GetStream());
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

            writer.WriteLine(command + "|" + EncodePayload(payload));
            return reader.ReadLine() ?? "ERR|NO_RESPONSE";
        }
    }

    internal class CredentialsPayload
    {
        public string Email { get; set; } = "";
        public string Password { get; set; } = "";
    }

    internal sealed class FileUploadPayload : CredentialsPayload
    {
        public int ConversationId { get; set; }
        public string FileName { get; set; } = "";
        public long Size { get; set; }
    }

    internal sealed class FileDownloadPayload : CredentialsPayload
    {
        public string FileId { get; set; } = "";
    }

    internal sealed class GroupCreatePayload : CredentialsPayload
    {
        public string Title { get; set; } = "";
        public List<string> MemberEmails { get; set; } = new();
    }
    internal sealed class RegistrationPayload : CredentialsPayload
    {
        public string FullName { get; set; } = "";
        public string Username { get; set; } = "";
        public string Nametag { get; set; } = "";
    }
}
