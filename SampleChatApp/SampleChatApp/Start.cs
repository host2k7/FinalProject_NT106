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
        }

        private void loginformbtn_Click(object sender, EventArgs e)
        {
            loginform.Show();
            loginform.BringToFront();
        }

        private void regisformbtn_Click(object sender, EventArgs e)
        {
            regisform.Show();
            regisform.BringToFront();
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

    // Chỉnh sửa địa chỉ IP máy ảo VM tại đây
    internal static class ServerApi
    {
        internal const string Host = "IP public của máy ảo";
        internal const int Port = 9999;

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
            using NetworkStream stream = client.GetStream();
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

    internal sealed class RegistrationPayload : CredentialsPayload
    {
        public string FullName { get; set; } = "";
        public string Username { get; set; } = "";
        public string Nametag { get; set; } = "";
    }
}
