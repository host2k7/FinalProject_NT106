using ChatProtocol;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace SampleChatApp;

// Kết nối riêng trên cùng cổng 9999. Không gửi dữ liệu phục hồi qua TCP thường.
internal static class PasswordResetApi
{
    internal static string Send(string command, object payload)
    {
        string fingerprint = (Environment.GetEnvironmentVariable("CHATAPP_RESET_CERT_SHA256") ?? "")
            .Replace(":", "").Replace(" ", "").Trim();
        byte[] pin;
        try { pin = Convert.FromHexString(fingerprint); }
        catch (FormatException) { return "ERR|CLIENT_CERT_NOT_CONFIGURED"; }
        if (pin.Length != 32) return "ERR|CLIENT_CERT_NOT_CONFIGURED";

        using var client = new TcpClient();
        client.ConnectAsync(ServerApi.Host, ServerApi.Port).WaitAsync(TimeSpan.FromSeconds(10))
            .GetAwaiter().GetResult();
        client.ReceiveTimeout = 90_000;
        client.SendTimeout = 15_000;
        using var stream = client.GetStream();
        byte[] hello = Encoding.ASCII.GetBytes("PASSWORD_RESET_TLS\n");
        stream.Write(hello, 0, hello.Length);
        string ready = FileFraming.ReadHeaderLine(stream, 1024) ?? "ERR|NO_RESPONSE";
        if (ready != "READY|TLS")
            return ready is "ERR|RATE_LIMIT" or "ERR|RESET_NOT_CONFIGURED" or "DENIED"
                ? ready : "ERR|NO_RESPONSE";

        using var tls = new SslStream(stream, leaveInnerStreamOpen: false,
            userCertificateValidationCallback: (_, certificate, _, _) =>
            {
                if (certificate is not X509Certificate2 cert) return false;
                DateTime t = DateTime.UtcNow;
                return t >= cert.NotBefore.ToUniversalTime() && t <= cert.NotAfter.ToUniversalTime() &&
                    CryptographicOperations.FixedTimeEquals(pin, cert.GetCertHash(HashAlgorithmName.SHA256));
            });
        tls.AuthenticateAsClient(new SslClientAuthenticationOptions
        {
            TargetHost = ServerApi.Host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
        });

        using var writer = new StreamWriter(tls, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        writer.WriteLine(command + "|" + ServerApi.EncodePayload(payload));
        return FileFraming.ReadHeaderLine(tls, 4096) ?? "ERR|NO_RESPONSE";
    }
}
