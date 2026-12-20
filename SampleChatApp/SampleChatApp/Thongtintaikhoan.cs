using SampleChatApp.Ui;
using System;
using System.Drawing;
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

            Text = "Thông tin tài khoản";
            Theme.StyleForm(this);
            tennguoidung.Font = Theme.Title;
            tennguoidung.ForeColor = Theme.Text;
            foreach (Label value in new[] { usernamethongtin, emailthongtin, tagnamethongtin })
            {
                value.ForeColor = Theme.Text;
                value.Font = Theme.Body;
            }
            foreach (Label caption in new[] { label1, label2, label3 })
            {
                caption.ForeColor = Theme.Faint;
                caption.Font = new Font("Segoe UI Semibold", 8.5F);
            }
            panelthongtin.BackColor = Theme.List;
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

