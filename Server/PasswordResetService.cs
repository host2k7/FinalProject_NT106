using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Server;

// Trạng thái phục hồi chỉ tồn tại trong RAM của server; không lưu OTP/token thô.
internal sealed class PasswordResetService
{
    internal static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan ResendDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RequestWindow = TimeSpan.FromHours(1);
    private const int MaxAttempts = 5;
    private const int MaxRequests = 5;
    private const int MaxEntries = 5000;
    private readonly object gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly byte[] secret = RandomNumberGenerator.GetBytes(32);
    private readonly Func<DateTimeOffset> now;

    internal PasswordResetService(Func<DateTimeOffset>? clock = null) =>
        now = clock ?? (() => DateTimeOffset.UtcNow);

    private sealed class Entry
    {
        public DateTimeOffset WindowStart;
        public DateTimeOffset LastRequest;
        public int Requests;
        public bool Sending;
        public DateTimeOffset Expires;
        public int Attempts;
        public byte[]? OtpHash;
        public byte[]? TokenHash;
    }

    private byte[] Digest(string key, string purpose, string value) =>
        HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(key + "\n" + purpose + "\n" + value));

    // deliver == null với email không tồn tại: phản hồi giống tài khoản tồn tại.
    internal string RequestCode(string key, Action<string>? deliver)
    {
        Entry entry;
        string code;
        lock (gate)
        {
            DateTimeOffset t = now();
            foreach (string stale in entries.Where(p => !p.Value.Sending &&
                         t - p.Value.WindowStart >= RequestWindow &&
                         p.Value.Expires <= t).Select(p => p.Key).ToArray())
                entries.Remove(stale);

            if (!entries.TryGetValue(key, out var existing))
            {
                if (entries.Count >= MaxEntries) return "ERR|RATE_LIMIT";
                entry = new Entry { WindowStart = t };
                entries.Add(key, entry);
            }
            else entry = existing;

            if (entry.Sending || (entry.Requests > 0 && t - entry.LastRequest < ResendDelay))
                return "ERR|RATE_LIMIT";
            if (t - entry.WindowStart >= RequestWindow)
            {
                entry.WindowStart = t;
                entry.Requests = 0;
            }
            if (entry.Requests >= MaxRequests) return "ERR|RATE_LIMIT";

            entry.Requests++;
            entry.LastRequest = t;
            entry.Sending = true;
            entry.Attempts = 0;
            entry.OtpHash = null;
            entry.TokenHash = null; // gửi lại mã sẽ vô hiệu cả mã và token cũ
            code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        }

        bool sent = false;
        try
        {
            if (deliver != null)
            {
                deliver(code);
                sent = true;
            }
        }
        finally
        {
            lock (gate)
            {
                entry.Sending = false;
                entry.Expires = now() + OtpLifetime;
                if (sent) entry.OtpHash = Digest(key, "otp", code);
            }
        }
        return "OK|OTP_SENT";
    }

    internal string VerifyCode(string key, string code)
    {
        lock (gate)
        {
            if (!entries.TryGetValue(key, out var e) || e.Sending ||
                e.OtpHash is null || e.Expires <= now())
                return "ERR|OTP_INVALID";

            // Mỗi lần xác thực, kể cả định dạng sai, đều tính vào giới hạn.
            if (code.Length != 6 || code.Any(c => c < '0' || c > '9') ||
                !CryptographicOperations.FixedTimeEquals(e.OtpHash, Digest(key, "otp", code)))
            {
                if (++e.Attempts >= MaxAttempts) e.OtpHash = null;
                return "ERR|OTP_INVALID";
            }

            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            e.OtpHash = null;
            e.TokenHash = Digest(key, "reset", token);
            e.Expires = now() + OtpLifetime;
            return "OK|OTP_VERIFIED|" + token;
        }
    }

    // Tiêu thụ token nguyên tử trước khi cập nhật DB, chống hai yêu cầu chạy đồng thời.
    internal bool TryConsumeToken(string key, string token)
    {
        lock (gate)
        {
            if (token.Length != 64 ||
                !entries.TryGetValue(key, out var e) || e.Sending ||
                e.TokenHash is null || e.Expires <= now() ||
                !CryptographicOperations.FixedTimeEquals(e.TokenHash, Digest(key, "reset", token)))
                return false;

            e.TokenHash = null;
            return true;
        }
    }
}
