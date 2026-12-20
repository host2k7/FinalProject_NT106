using System.Globalization;

namespace SampleChatApp.Ui
{
    // public vì test xUnit dùng làm tham số [Theory].
    public enum FileKind { Image, Pdf, Word, Other }

    // Tin server đẩy về. Với FILE: Text = tên file.
    internal sealed record PushMessage(
        int ConversationId, string SenderEmail, DateTime SentAtUtc, string Text, string? FileId, long FileSize);

    // Logic thuần của giao diện chat (không đụng control) để unit test được.
    internal static class ChatFormat
    {
        private static readonly TimeSpan GroupWindow = TimeSpan.FromMinutes(5);

        // MSG|convId|sender|sentAtUtc|text   ·   FILE|convId|sender|sentAtUtc|fileId|size|name
        public static PushMessage? ParsePush(string line)
        {
            bool isFile = line.StartsWith("FILE|", StringComparison.Ordinal);
            if (!isFile && !line.StartsWith("MSG|", StringComparison.Ordinal)) return null;

            string[] p = line.Split('|', isFile ? 7 : 5);
            if (p.Length != (isFile ? 7 : 5) ||
                !int.TryParse(p[1], out int convId) ||
                !DateTime.TryParse(p[3], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime sentAt))
                return null;

            if (!isFile) return new PushMessage(convId, p[2], sentAt, p[4], null, 0);
            if (!long.TryParse(p[5], out long size)) return null;
            return new PushMessage(convId, p[2], sentAt, p[6], p[4], size);
        }

        public static string ListTime(DateTime utc, DateTime nowLocal)
        {
            DateTime local = utc.ToLocalTime();
            if (local.Date == nowLocal.Date) return local.ToString("HH:mm");
            if (local.Date == nowLocal.Date.AddDays(-1)) return "Hôm qua";
            return local.ToString("dd/MM");
        }

        public static string DayDivider(DateTime utc, DateTime nowLocal)
        {
            DateTime local = utc.ToLocalTime();
            if (local.Date == nowLocal.Date) return "Hôm nay";
            if (local.Date == nowLocal.Date.AddDays(-1)) return "Hôm qua";
            return local.ToString("dd/MM/yyyy");
        }

        public static string Preview(string? lastText, bool isFile, string? lastSender, string myEmail)
        {
            if (lastText == null) return "Chưa có tin nhắn";
            string body = isFile
                ? $"{(Kind(lastText) == FileKind.Image ? "🖼" : "📎")} {lastText}"
                : string.Join(" ", lastText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            bool mine = string.Equals(lastSender?.Trim(), myEmail.Trim(), StringComparison.OrdinalIgnoreCase);
            return mine ? "Bạn: " + body : body;
        }

        public static string Badge(int unread) => unread <= 0 ? "" : unread > 99 ? "99+" : unread.ToString();

        // Tin mới bắt đầu nhóm khi: khác người gửi, cách tin trước > 5 phút, hoặc sang ngày khác (giờ local).
        public static bool StartsNewGroup(string? prevSender, DateTime? prevUtc, string sender, DateTime utc)
        {
            if (prevSender == null || prevUtc == null) return true;
            if (!string.Equals(prevSender, sender, StringComparison.OrdinalIgnoreCase)) return true;
            if (utc - prevUtc.Value > GroupWindow) return true;
            return utc.ToLocalTime().Date != prevUtc.Value.ToLocalTime().Date;
        }

        public static string Size(long bytes) =>
            bytes < 1024 ? $"{bytes} B"
            : bytes < 1024 * 1024 ? $"{(bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} KB"
            : $"{(bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture)} MB";

        public static FileKind Kind(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" => FileKind.Image,
            ".pdf" => FileKind.Pdf,
            ".docx" => FileKind.Word,
            _ => FileKind.Other
        };

        public static bool CanPreview(string fileName) => Kind(fileName) != FileKind.Other;
    }
}
