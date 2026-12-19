using System;
using System.Windows.Forms;

namespace SampleChatApp
{
    public partial class Thongtintaikhoan : Form
    {
        private readonly string email_login;
        private readonly string password_login;

        public Thongtintaikhoan(string email_login, string password_login)
        {
            InitializeComponent();
            this.email_login = email_login;
            this.password_login = password_login;
        }

        private void Thongtintaikhoan_Load(object sender, EventArgs e)
        {
            try
            {
                string response = ServerApi.Send("PROFILE", new CredentialsPayload
                {
                    Email = email_login,
                    Password = password_login
                });
                ProfilePayload profile = ServerApi.DecodeData<ProfilePayload>(response);

                tennguoidung.Text = profile.FullName;
                usernamethongtin.Text = profile.Username;
                emailthongtin.Text = profile.Email;
                tagnamethongtin.Text = profile.Nametag;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Không tải được thông tin tài khoản: " + ex.Message,
                    "Lỗi server",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private sealed class ProfilePayload
        {
            public ProfilePayload() { }
            public string FullName { get; set; } = "";
            public string Username { get; set; } = "";
            public string Email { get; set; } = "";
            public string Nametag { get; set; } = "";
        }

        private void tagnamethongtin_Click(object sender, EventArgs e)
        {

        }
    }
}

