using ChatProtocol;
using System.Security.Cryptography;

namespace Server
{
    public partial class Server
    {
        private RSA? serverKey;   // Client <-> Server
        private SecureBus? secureBus; // Server <-> Redis

        private void LoadKeys()
        {
            bool cluster = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHATAPP_REDIS"));
            string? path = Environment.GetEnvironmentVariable("CHATAPP_SERVER_KEY");
            if (string.IsNullOrWhiteSpace(path))
            {
                // Nhiều server phải dùng chung một khóa, nên chỉ tự tạo khi chạy một server.
                if (cluster) throw new InvalidOperationException("Chạy cụm cần CHATAPP_SERVER_KEY.");
                path = Path.Combine(AppContext.BaseDirectory, "server-key.pem");
                if (!File.Exists(path))
                {
                    using var created = RSA.Create(2048);
                    File.WriteAllText(path, created.ExportPkcs8PrivateKeyPem());
                }
            }
            serverKey = ReadKey(path);
            AddMessage("Đặt trên máy client: CHATAPP_SERVER_KEY_SHA256=" + SecureChannel.Fingerprint(serverKey));

            if (!cluster) return;
            string busPath = Environment.GetEnvironmentVariable("CHATAPP_BUS_KEY")
                ?? throw new InvalidOperationException("Chạy cụm cần CHATAPP_BUS_KEY.");
            secureBus = new SecureBus(ReadKey(busPath));
        }

        private static RSA ReadKey(string path)
        {
            var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(path));
            if (rsa.KeySize < 2048) throw new InvalidOperationException("Khóa RSA phải từ 2048 bit.");
            return rsa;
        }
    }
}
