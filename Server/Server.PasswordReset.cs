using ChatProtocol;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Server;

public partial class Server
{
    private readonly PasswordResetService passwordReset = new();
    private readonly object resetRateLock = new();
    private readonly Dictionary<string, (DateTimeOffset Start, int Count)> resetIpRates = new();
    private DateTimeOffset resetGlobalStart;
    private int resetGlobalCount;

    private bool AllowResetRequest(string ip)
    {
        lock (resetRateLock)
        {
            var t = DateTimeOffset.UtcNow;
            if (t - resetGlobalStart >= TimeSpan.FromMinutes(1))
            {
                resetGlobalStart = t;
                resetGlobalCount = 0;
                resetIpRates.Clear();
            }
            if (resetGlobalCount >= 120) return false;
            resetIpRates.TryGetValue(ip, out var rate);
            if (rate.Count >= 20) return false;
            resetIpRates[ip] = (resetGlobalStart, rate.Count + 1);
            resetGlobalCount++;
            return true;
        }
    }

    // Chỉ nhận các lệnh phục hồi bên trong TLS, không thông qua Base64/TCP thường.
    // Dòng mở đầu không chứa email, OTP hoặc mật khẩu.
    private void HandlePasswordResetTls(Socket client, Stream stream)
    {
        client.ReceiveTimeout = 15_000;
        client.SendTimeout = 15_000;
        using var preface = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        string ip = (client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
        if (!AllowResetRequest(ip))
        {
            preface.WriteLine("ERR|RATE_LIMIT");
            return;
        }

        string? certFile = Environment.GetEnvironmentVariable("CHATAPP_RESET_CERT_PATH");
        string? certPassword = Environment.GetEnvironmentVariable("CHATAPP_RESET_CERT_PASSWORD");
        if (string.IsNullOrWhiteSpace(certFile) || !File.Exists(certFile))
        {
            preface.WriteLine("ERR|RESET_NOT_CONFIGURED");
            return;
        }

        X509Certificate2 cert;
        try
        {
            cert = X509CertificateLoader.LoadPkcs12FromFile(certFile, certPassword,
                X509KeyStorageFlags.UserKeySet);
        }
        catch
        {
            AddMessage("Không tải được chứng chỉ TLS phục hồi mật khẩu.");
            preface.WriteLine("ERR|RESET_NOT_CONFIGURED");
            return;
        }
        using (cert)
        {
            if (!cert.HasPrivateKey || DateTime.UtcNow < cert.NotBefore.ToUniversalTime() ||
                DateTime.UtcNow > cert.NotAfter.ToUniversalTime())
            {
                preface.WriteLine("ERR|RESET_NOT_CONFIGURED");
                return;
            }

            preface.WriteLine("READY|TLS");
            using var tls = new SslStream(stream, leaveInnerStreamOpen: true);
            tls.AuthenticateAsServer(cert, clientCertificateRequired: false,
                enabledSslProtocols: SslProtocols.Tls12 | SslProtocols.Tls13,
                checkCertificateRevocation: false);

            string line = FileFraming.ReadHeaderLine(tls, 8192) ?? "";
            int sep = line.IndexOf('|');
            string response = "ERR|INVALID_INPUT";
            if (sep > 0)
            {
                try { response = ProcessPasswordReset(line[..sep], line[(sep + 1)..]); }
                catch
                {
                    // Không ghi nội dung payload, OTP, token, mật khẩu hay thông tin SMTP vào log.
                    AddMessage("Lỗi xử lý phục hồi mật khẩu (kiểm tra cấu hình SQL/SMTP).");
                    response = "ERR|SERVER";
                }
            }
            using var writer = new StreamWriter(tls, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            writer.WriteLine(response);
        }
    }

    private sealed class PasswordResetRequest
    {
        public PasswordResetRequest() { }
        public string? Email { get; set; }
        public string? Otp { get; set; }
        public string? ResetToken { get; set; }
        public string? NewPassword { get; set; }
    }

    private string ProcessPasswordReset(string command, string payload)
    {
        if (command is not ("RESET_REQUEST" or "RESET_VERIFY" or "RESET_CONFIRM"))
            return "ERR|UNKNOWN_COMMAND";

        PasswordResetRequest r;
        try { r = DecodePayload<PasswordResetRequest>(payload); }
        catch { return "ERR|INVALID_INPUT"; }
        string email = r.Email?.Trim() ?? "";
        if (!ValidResetEmail(email)) return "ERR|INVALID_INPUT";

        if (command == "RESET_REQUEST" && !ResetMailConfigured())
            return "ERR|MAIL_NOT_CONFIGURED";

        var account = FindResetAccount(email);
        // Dùng ID và email chính xác từ DB để ràng buộc mã vào đúng tài khoản.
        string key = account is { } a
            ? "account:" + a.Id.ToString(CultureInfo.InvariantCulture) + ":" + a.Email
            : "unknown:" + email.ToUpperInvariant();

        switch (command)
        {
            case "RESET_REQUEST":
                try
                {
                    return passwordReset.RequestCode(key,
                        account is { } found ? code => SendResetMail(found.Email, code) : null);
                }
                catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException)
                {
                    // Không tiết lộ tài khoản tồn tại qua phản hồi SMTP lỗi.
                    AddMessage("Gửi OTP không thành công. Kiểm tra Gmail/App Password và mạng SMTP.");
                    return "OK|OTP_SENT";
                }

            case "RESET_VERIFY":
                return passwordReset.VerifyCode(key, r.Otp ?? "");

            case "RESET_CONFIRM":
                string newPassword = r.NewPassword ?? "";
                // Login hiện tại Trim() mật khẩu, nên không nhận khoảng trắng đầu/cuối.
                if (newPassword.Length is < 8 or > 128 || newPassword != newPassword.Trim())
                    return "ERR|PASSWORD_POLICY";

                if (account is not { } target ||
                    !passwordReset.TryConsumeToken(key, r.ResetToken ?? ""))
                    return "ERR|RESET_INVALID";

                string hash = HashPassword(newPassword);
                using (var con = new SqlConnection(DbConnectionString))
                using (var sql = new SqlCommand("""
                    UPDATE dbo.TaiKhoan SET PasswordHash = @hash
                    WHERE UserId = @id AND email = @email;
                    """, con))
                {
                    sql.Parameters.Add("@hash", SqlDbType.NVarChar, 256).Value = hash;
                    sql.Parameters.Add("@id", SqlDbType.Int).Value = target.Id;
                    sql.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = target.Email;
                    con.Open();
                    if (sql.ExecuteNonQuery() != 1) return "ERR|RESET_INVALID";
                }
                // Đóng các phiên chat đang tồn tại của tài khoản đã đổi mật khẩu.
                ChatSession[] active;
                lock (sessionsLock)
                    active = sessions.Where(s => string.Equals(s.Email.Trim(), target.Email,
                        StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (var session in active)
                    try { session.Socket.Close(); } catch { }
                return "OK|PASSWORD_RESET";

            default:
                return "ERR|UNKNOWN_COMMAND";
        }
    }

    private static bool ValidResetEmail(string email) =>
        email.Length is > 0 and <= 320 &&
        MailAddress.TryCreate(email, out var address) &&
        string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);

    private (int Id, string Email)? FindResetAccount(string email)
    {
        using var con = new SqlConnection(DbConnectionString);
        using var cmd = new SqlCommand("SELECT UserId, email FROM dbo.TaiKhoan WHERE email = @email;", con);
        cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email;
        con.Open();
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        string stored = reader.GetString(1).Trim();
        // Gửi tới địa chỉ gốc, không gửi tới một alias do collation SQL coi là bằng nhau.
        if (!string.Equals(stored, email, StringComparison.OrdinalIgnoreCase) || !ValidResetEmail(stored))
            return null;
        return (reader.GetInt32(0), stored);
    }

    private static bool ResetMailConfigured() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHATAPP_SMTP_EMAIL")) &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHATAPP_SMTP_APP_PASSWORD"));

    private static void SendResetMail(string recipient, string code)
    {
        string sender = Environment.GetEnvironmentVariable("CHATAPP_SMTP_EMAIL")!.Trim();
        string appPassword = Environment.GetEnvironmentVariable("CHATAPP_SMTP_APP_PASSWORD")!.Replace(" ", "");
        using var message = new MailMessage
        {
            From = new MailAddress(sender, "NT106 Chat"),
            Subject = "Mã OTP đặt lại mật khẩu",
            Body = $"Mã OTP của bạn là: {code}\n\nMã có hiệu lực trong 5 phút và chỉ dùng một lần.\n" +
                   "Không chia sẻ mã này. Nếu bạn không yêu cầu đổi mật khẩu, hãy bỏ qua email.",
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8
        };
        message.To.Add(new MailAddress(recipient));
        using var smtp = new SmtpClient("smtp.gmail.com", 587)
        {
            EnableSsl = true,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(sender, appPassword),
            Timeout = 20_000
        };
        smtp.Send(message);
    }
}
