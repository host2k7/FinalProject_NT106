using System.Text;

namespace ChatProtocol
{
    // Dùng chung cho Server và SampleChatApp (client link file này).
    // Dòng header đọc từng byte thẳng từ stream: StreamReader sẽ đọc lố sang phần byte thô của file.
    internal static class FileFraming
    {
        public const long MaxFileSize = 50L * 1024 * 1024;

        public static string? ReadHeaderLine(Stream s, int maxBytes = 64 * 1024)
        {
            var bytes = new List<byte>();
            while (true)
            {
                int b = s.ReadByte();
                if (b == -1)
                {
                    if (bytes.Count == 0) return null;
                    break;
                }
                if (b == '\n') break;
                if (bytes.Count >= maxBytes)
                    throw new InvalidDataException("Header quá dài.");
                bytes.Add((byte)b);
            }
            if (bytes.Count > 0 && bytes[^1] == '\r') bytes.RemoveAt(bytes.Count - 1);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        public static void CopyExactly(Stream src, Stream dst, long count, Action<long>? progress = null)
        {
            byte[] buffer = new byte[64 * 1024];
            long copied = 0;
            while (copied < count)
            {
                int n = src.Read(buffer, 0, (int)Math.Min(buffer.Length, count - copied));
                if (n == 0) throw new EndOfStreamException("Kết nối đóng trước khi nhận đủ file.");
                dst.Write(buffer, 0, n);
                copied += n;
                progress?.Invoke(copied);
            }
        }

        public static bool IsImage(string fileName) =>
            Path.GetExtension(fileName).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp";
    }
}
