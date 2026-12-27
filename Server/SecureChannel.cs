using System.Buffers.Binary;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;

namespace ChatProtocol
{
    // Lớp mã hóa Client <-> Server (dùng chung, client link file này). Giải thích: docs/MA-HOA.md
    //   RSA-OAEP chỉ dùng MỘT lần để gửi "bí mật chung"; dữ liệu sau đó mã hóa bằng AES-256-GCM.
    internal static class SecureChannel
    {
        // Nhãn gửi dạng thô để HAProxy biết chuyển tới node nào.
        public const string AppPreface = "SECURE|A";
        public const string MediaPreface = "SECURE|M";

        public static string Fingerprint(RSA key) =>
            Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));

        public static Stream ConnectAsClient(Stream raw, string pinnedFingerprint, string preface = AppPreface)
        {
            string pin = pinnedFingerprint.Replace(":", "").Replace(" ", "");
            if (pin.Length != 64)
                throw new AuthenticationException("Chưa cấu hình CHATAPP_SERVER_KEY_SHA256.");

            WriteLine(raw, preface);
            string hello = FileFraming.ReadHeaderLine(raw, 4096) ?? "";
            string[] parts = hello.Split('|');
            if (parts.Length != 3 || parts[0] != "KEY")
                throw new AuthenticationException("Server không bắt tay mã hóa.");

            byte[] publicKey = Convert.FromBase64String(parts[1]);
            byte[] serverRandom = Convert.FromBase64String(parts[2]);
            // Chống giả mạo server: khóa công khai nhận được phải khớp dấu vân tay đã biết trước.
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(publicKey)), pin, StringComparison.OrdinalIgnoreCase))
                throw new AuthenticationException("Khóa công khai của server không khớp (có thể bị giả mạo).");

            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
            byte[] secret = RandomNumberGenerator.GetBytes(32);
            string reply = "SECRET|" + Convert.ToBase64String(rsa.Encrypt(secret, RSAEncryptionPadding.OaepSHA256));
            WriteLine(raw, reply);

            var (toServer, toClient) = DeriveKeys(secret, serverRandom, preface, hello, reply);
            return new SecureStream(raw, sendKey: toServer, receiveKey: toClient);
        }

        // Gọi sau khi server đã đọc dòng preface.
        public static Stream AcceptAsServer(Stream raw, RSA privateKey, string preface)
        {
            byte[] serverRandom = RandomNumberGenerator.GetBytes(32); // mới mỗi kết nối: chống phát lại
            string hello = "KEY|" + Convert.ToBase64String(privateKey.ExportSubjectPublicKeyInfo()) +
                           "|" + Convert.ToBase64String(serverRandom);
            WriteLine(raw, hello);

            string reply = FileFraming.ReadHeaderLine(raw, 4096) ?? "";
            if (!reply.StartsWith("SECRET|", StringComparison.Ordinal))
                throw new AuthenticationException("Client không bắt tay mã hóa.");
            byte[] secret;
            lock (privateKey)
                secret = privateKey.Decrypt(Convert.FromBase64String(reply[7..]), RSAEncryptionPadding.OaepSHA256);

            var (toServer, toClient) = DeriveKeys(secret, serverRandom, preface, hello, reply);
            return new SecureStream(raw, sendKey: toClient, receiveKey: toServer);
        }

        // HKDF: từ 1 bí mật tạo 2 khóa AES, mỗi chiều một khóa. Trộn cả nội dung bắt tay
        // nên nếu ai sửa dù 1 ký tự lúc bắt tay thì hai bên ra khóa khác nhau.
        private static (byte[], byte[]) DeriveKeys(byte[] secret, byte[] salt, params string[] transcript)
        {
            byte[] info = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", transcript)));
            byte[] keys = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 64, salt, info);
            return (keys[..32], keys[32..]);
        }

        private static void WriteLine(Stream s, string line) => s.Write(Encoding.UTF8.GetBytes(line + "\n"));
    }

    // Bọc một Stream: mọi byte ghi vào được mã hóa, mọi byte đọc ra được giải mã.
    // Gói tin: [4 byte độ dài][bản mã][16 byte tag]. Nonce = số thứ tự gói, không gửi đi,
    // nên gói bị sửa, lặp lại, đảo thứ tự hay bị bỏ bớt đều làm giải mã thất bại.
    internal sealed class SecureStream(Stream inner, byte[] sendKey, byte[] receiveKey) : Stream
    {
        private const int MaxRecord = 16 * 1024;
        private const int TagSize = 16;
        private readonly AesGcm sender = new(sendKey, TagSize);
        private readonly AesGcm receiver = new(receiveKey, TagSize);
        private readonly object writeLock = new();
        private ulong sendCount, receiveCount;
        private byte[] pending = [];
        private int offset;

        private static byte[] Nonce(ulong count)
        {
            byte[] nonce = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), count);
            return nonce;
        }

        public override void Write(byte[] buffer, int start, int count) => Write(buffer.AsSpan(start, count));

        public override void Write(ReadOnlySpan<byte> data)
        {
            lock (writeLock)
            {
                while (data.Length > 0)
                {
                    int size = Math.Min(data.Length, MaxRecord);
                    byte[] record = new byte[4 + size + TagSize];
                    BinaryPrimitives.WriteInt32BigEndian(record, size);
                    sender.Encrypt(Nonce(sendCount++), data[..size], record.AsSpan(4, size),
                        record.AsSpan(4 + size), record.AsSpan(0, 4));
                    inner.Write(record);
                    data = data[size..];
                }
            }
        }

        public override int Read(byte[] buffer, int start, int count) => Read(buffer.AsSpan(start, count));

        public override int Read(Span<byte> destination)
        {
            if (destination.Length == 0) return 0;
            if (offset == pending.Length && !ReadRecord()) return 0;
            int n = Math.Min(destination.Length, pending.Length - offset);
            pending.AsSpan(offset, n).CopyTo(destination);
            offset += n;
            return n;
        }

        private bool ReadRecord()
        {
            byte[] header = new byte[4];
            int got = inner.ReadAtLeast(header, 4, throwOnEndOfStream: false);
            if (got == 0) return false;
            if (got < 4) throw new EndOfStreamException("Gói mã hóa bị cắt ngang.");

            int size = BinaryPrimitives.ReadInt32BigEndian(header);
            if (size <= 0 || size > MaxRecord) throw new InvalidDataException("Độ dài gói mã hóa sai.");
            byte[] body = new byte[size + TagSize];
            inner.ReadExactly(body);

            byte[] plain = new byte[size];
            receiver.Decrypt(Nonce(receiveCount++), body.AsSpan(0, size), body.AsSpan(size), plain, header);
            pending = plain;
            offset = 0;
            return true;
        }

        public override void Flush() => inner.Flush();
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long o, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
