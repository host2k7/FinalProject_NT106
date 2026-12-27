using SampleChatApp.Ui;
using System.Drawing;
using System.Net.Mail;
using System.Security.Authentication;

namespace SampleChatApp;

// Form độc lập, chỉ bổ sung vào Start; không thay đổi màn hình chat của nhóm.
internal sealed class ForgotPasswordForm : Form
{
    private readonly FlowLayoutPanel body = new();
    private readonly Label heading = new();
    private readonly Label emailLabel = new();
    private readonly Label otpLabel = new();
    private readonly Label passwordLabel = new();
    private readonly Label confirmLabel = new();
    private readonly Label status = new();
    private readonly TextBox emailBox = new();
    private readonly TextBox otpBox = new();
    private readonly TextBox passwordBox = new();
    private readonly TextBox confirmBox = new();
    private readonly Button primary = new();
    private readonly Button resend = new();
    private readonly Button back = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private DateTimeOffset nextSend;
    private string resetToken = "";
    private int step;
    private bool busy;

    internal string AccountEmail => emailBox.Text.Trim();

    internal ForgotPasswordForm(string existingEmail)
    {
        Text = "Khôi phục mật khẩu";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(480, 470);
        BackColor = Theme.Chat;
        ForeColor = Theme.Text;
        Font = Theme.Body;

        body.Dock = DockStyle.Fill;
        body.FlowDirection = FlowDirection.TopDown;
        body.WrapContents = false;
        body.AutoScroll = true;
        body.Padding = new Padding(24, 20, 20, 20);
        Controls.Add(body);

        heading.Font = Theme.Title;
        heading.ForeColor = Theme.Text;
        heading.AutoSize = true;
        heading.Margin = new Padding(0, 0, 0, 16);
        body.Controls.Add(heading);
        AddField(emailLabel, "Email đã đăng ký", emailBox, 320);
        AddField(otpLabel, "Mã OTP (6 chữ số)", otpBox, 6);
        AddField(passwordLabel, "Mật khẩu mới (8–128 ký tự)", passwordBox, 128);
        AddField(confirmLabel, "Xác nhận mật khẩu", confirmBox, 128);
        passwordBox.UseSystemPasswordChar = true;
        confirmBox.UseSystemPasswordChar = true;
        emailBox.Text = existingEmail;

        status.AutoSize = true;
        status.MaximumSize = new Size(420, 0);
        status.Margin = new Padding(0, 8, 0, 12);
        status.ForeColor = Theme.Muted;
        body.Controls.Add(status);
        AddButton(primary, true);
        AddButton(resend, false);
        AddButton(back, false);
        AcceptButton = primary;

        primary.Click += async (_, _) => await PrimaryClickAsync();
        resend.Click += async (_, _) => await RequestCodeAsync();
        back.Click += (_, _) =>
        {
            if (busy) return;
            if (step == 0) Close();
            else
            {
                resetToken = "";
                otpBox.Clear();
                passwordBox.Clear();
                confirmBox.Clear();
                ShowStep(0);
            }
        };

        timer.Tick += (_, _) => RefreshActions();
        timer.Start();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
        FormClosed += (_, _) => { timer.Dispose(); resetToken = ""; };
        ShowStep(0);
    }

    private void AddField(Label label, string text, TextBox box, int maxLength)
    {
        label.Text = text;
        label.AutoSize = true;
        label.ForeColor = Theme.Muted;
        label.Margin = new Padding(0, 0, 0, 5);
        body.Controls.Add(label);
        box.Width = 420;
        box.MaxLength = maxLength;
        box.Font = Theme.Body;
        box.BackColor = Theme.Nav;
        box.ForeColor = Theme.Text;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.Margin = new Padding(0, 0, 0, 12);
        body.Controls.Add(box);
    }

    private void AddButton(Button button, bool isPrimary)
    {
        button.Width = 420;
        button.Height = 38;
        button.Margin = new Padding(0, 0, 0, 8);
        if (isPrimary) Theme.StylePrimary(button); else Theme.StyleSecondary(button);
        body.Controls.Add(button);
    }

    private void ShowStep(int next)
    {
        step = next;
        heading.Text = step switch
        {
            0 => "Quên mật khẩu",
            1 => "Xác thực mã OTP",
            _ => "Đặt mật khẩu mới"
        };
        emailBox.ReadOnly = step != 0;
        otpLabel.Visible = otpBox.Visible = step == 1;
        passwordLabel.Visible = passwordBox.Visible = confirmLabel.Visible = confirmBox.Visible = step == 2;
        resend.Visible = step == 1;
        back.Text = step == 0 ? "Quay lại đăng nhập" : "Đổi email / bắt đầu lại";
        primary.Text = step switch { 0 => "Gửi mã OTP", 1 => "Xác thực", _ => "Đổi mật khẩu" };
        SetStatus(step switch
        {
            0 => "Nhập email của tài khoản bạn đã đăng ký.",
            1 => "Nếu email hợp lệ và đã đăng ký, mã OTP sẽ được gửi đến hộp thư. Kiểm tra cả thư rác.",
            _ => "OTP đã được xác thực. Hãy chọn mật khẩu mới."
        });
        RefreshActions();
        if (Visible)
        {
            if (step == 0) emailBox.Focus();
            else if (step == 1) otpBox.Focus();
            else passwordBox.Focus();
        }
    }

    private void SetStatus(string message, bool error = false)
    {
        status.Text = message;
        status.ForeColor = error ? Theme.Danger : Theme.Muted;
    }

    private void RefreshActions()
    {
        int seconds = Math.Max(0, (int)Math.Ceiling((nextSend - DateTimeOffset.UtcNow).TotalSeconds));
        resend.Text = seconds > 0 ? $"Gửi lại mã sau {seconds}s" : "Gửi lại mã OTP";
        resend.Enabled = !busy && seconds == 0;
        primary.Enabled = !busy;
        back.Enabled = !busy;
        emailBox.Enabled = otpBox.Enabled = passwordBox.Enabled = confirmBox.Enabled = !busy;
    }

    private async Task<string> SendAsync(string command, object payload)
    {
        busy = true;
        RefreshActions();
        SetStatus("Đang xử lý, vui lòng chờ...");
        try
        {
            return await Task.Run(() => PasswordResetApi.Send(command, payload));
        }
        catch (AuthenticationException)
        {
            return "ERR|TLS_CERTIFICATE";
        }
        catch
        {
            return "ERR|CONNECTION";
        }
        finally
        {
            busy = false;
            RefreshActions();
        }
    }

    private async Task PrimaryClickAsync()
    {
        if (busy) return;
        if (step == 0) { await RequestCodeAsync(); return; }
        if (step == 1)
        {
            string otp = otpBox.Text.Trim();
            if (otp.Length != 6 || otp.Any(c => c < '0' || c > '9'))
            {
                SetStatus("OTP phải gồm đúng 6 chữ số.", true);
                return;
            }
            string reply = await SendAsync("RESET_VERIFY", new { Email = AccountEmail, Otp = otp });
            const string prefix = "OK|OTP_VERIFIED|";
            if (reply.StartsWith(prefix, StringComparison.Ordinal) && reply.Length == prefix.Length + 64)
            {
                resetToken = reply[prefix.Length..];
                otpBox.Clear();
                ShowStep(2);
            }
            else ShowError(reply);
            return;
        }

        string password = passwordBox.Text;
        if (password.Length is < 8 or > 128 || password != password.Trim() || password != confirmBox.Text)
        {
            SetStatus("Mật khẩu cần 8–128 ký tự, không có khoảng trắng đầu/cuối và hai lần nhập phải giống nhau.", true);
            return;
        }
        string result = await SendAsync("RESET_CONFIRM", new
        {
            Email = AccountEmail, ResetToken = resetToken, NewPassword = password
        });
        if (result == "OK|PASSWORD_RESET")
        {
            resetToken = "";
            passwordBox.Clear();
            confirmBox.Clear();
            MessageBox.Show(this, "Đổi mật khẩu thành công! Hãy đăng nhập bằng mật khẩu mới.",
                "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
            Close();
        }
        else
        {
            if (result is "ERR|RESET_INVALID" or "ERR|SERVER" or "ERR|CONNECTION")
            {
                resetToken = "";
                passwordBox.Clear();
                confirmBox.Clear();
                ShowStep(0);
            }
            ShowError(result);
        }
    }

    private async Task RequestCodeAsync()
    {
        if (busy) return;
        string email = AccountEmail;
        if (!MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Hãy nhập địa chỉ email hợp lệ.", true);
            return;
        }
        string response = await SendAsync("RESET_REQUEST", new { Email = email });
        if (response == "OK|OTP_SENT")
        {
            nextSend = DateTimeOffset.UtcNow.AddSeconds(60);
            otpBox.Clear();
            resetToken = "";
            ShowStep(1);
        }
        else
        {
            if (response == "ERR|RATE_LIMIT")
                nextSend = DateTimeOffset.UtcNow.AddSeconds(60);
            RefreshActions();
            ShowError(response);
        }
    }

    private void ShowError(string response)
    {
        SetStatus(response switch
        {
            "ERR|OTP_INVALID" => "Mã OTP không đúng, đã hết hạn hoặc đã vượt quá số lần thử. Hãy gửi lại mã khi cần.",
            "ERR|RATE_LIMIT" => "Bạn đã gửi quá nhiều yêu cầu. Chờ và thử lại sau.",
            "ERR|RESET_INVALID" => "Phiên đặt lại mật khẩu đã hết hạn hoặc đã dùng. Hãy bắt đầu lại.",
            "ERR|PASSWORD_POLICY" => "Mật khẩu chưa đáp ứng yêu cầu.",
            "ERR|MAIL_NOT_CONFIGURED" => "Server chưa cấu hình Gmail gửi OTP.",
            "ERR|RESET_NOT_CONFIGURED" => "Server chưa cấu hình chứng chỉ TLS.",
            "ERR|CLIENT_CERT_NOT_CONFIGURED" => "Client chưa có mã SHA-256 chứng chỉ TLS của server.",
            "ERR|TLS_CERTIFICATE" => "Chứng chỉ TLS không hợp lệ hoặc không trùng mã SHA-256. Kiểm tra lại cấu hình.",
            "ERR|CONNECTION" => "Không kết nối được server hoặc kết nối đã hết thời gian chờ.",
            "ERR|INVALID_INPUT" => "Dữ liệu không hợp lệ.",
            "DENIED" or "ERR|UNKNOWN_COMMAND" => "Server chưa hỗ trợ phiên bản quên mật khẩu này.",
            _ => "Server không xử lý được yêu cầu. Hãy kiểm tra cấu hình và thử lại."
        }, true);
    }
}
