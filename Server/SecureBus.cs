using System.Security.Cryptography;
using System.Text.Json;

namespace Server
{
    // Lớp mã hóa Server <-> Redis <-> Server. Redis chỉ thấy phong bì đã khóa.
    // Mỗi tin: khóa AES mới -> mã hóa nội dung; RSA-OAEP khóa lại khóa AES; RSA-PSS ký cả phong bì.
    internal sealed class SecureBus(RSA clusterKey)
    {
        private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);
        private readonly Dictionary<Guid, DateTimeOffset> seen = new();

        private sealed record Envelope(byte[] Key, byte[] Nonce, byte[] Data, byte[] Tag, byte[] Signature);
        private sealed record Content(Guid Id, DateTimeOffset SentAt, string Body);

        public string Seal(string body, DateTimeOffset? now = null)
        {
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(
                new Content(Guid.NewGuid(), now ?? DateTimeOffset.UtcNow, body));
            byte[] aesKey = RandomNumberGenerator.GetBytes(32);
            byte[] nonce = RandomNumberGenerator.GetBytes(12);
            byte[] data = new byte[plain.Length];
            byte[] tag = new byte[16];
            using (var aes = new AesGcm(aesKey, tag.Length)) aes.Encrypt(nonce, plain, data, tag);

            byte[] key, signature;
            lock (clusterKey)
            {
                key = clusterKey.Encrypt(aesKey, RSAEncryptionPadding.OaepSHA256);
                signature = clusterKey.SignData(Signed(key, nonce, tag, data),
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            }
            return JsonSerializer.Serialize(new Envelope(key, nonce, data, tag, signature));
        }

        private static byte[] Signed(byte[] key, byte[] nonce, byte[] tag, byte[] data) =>
            [.. key, .. nonce, .. tag, .. data];

        // Ném exception nếu tin bị giả mạo, bị sửa, quá cũ hoặc bị phát lại.
        public string Open(string message)
        {
            Envelope e = JsonSerializer.Deserialize<Envelope>(message)!;
            if (e.Key is null || e.Data is null || e.Signature is null || e.Nonce?.Length != 12 || e.Tag?.Length != 16)
                throw new CryptographicException("Tin Redis sai định dạng.");

            byte[] aesKey;
            lock (clusterKey)
            {
                if (!clusterKey.VerifyData(Signed(e.Key, e.Nonce, e.Tag, e.Data), e.Signature,
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                    throw new CryptographicException("Chữ ký tin Redis không hợp lệ.");
                aesKey = clusterKey.Decrypt(e.Key, RSAEncryptionPadding.OaepSHA256);
            }
            byte[] plain = new byte[e.Data.Length];
            using (var aes = new AesGcm(aesKey, e.Tag.Length)) aes.Decrypt(e.Nonce, e.Data, e.Tag, plain);
            Content content = JsonSerializer.Deserialize<Content>(plain)!;

            DateTimeOffset t = DateTimeOffset.UtcNow;
            if ((t - content.SentAt).Duration() > MaxAge)
                throw new CryptographicException("Tin Redis quá hạn (kiểm tra đồng hồ các server).");
            lock (seen)
            {
                foreach (var old in seen.Where(p => t - p.Value > MaxAge).Select(p => p.Key).ToArray())
                    seen.Remove(old);
                if (!seen.TryAdd(content.Id, content.SentAt))
                    throw new CryptographicException("Tin Redis bị phát lại.");
            }
            return content.Body;
        }
    }
}
