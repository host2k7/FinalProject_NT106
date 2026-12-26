using ChatProtocol;
using System.Net.Sockets;

namespace Server
{
    // Chia sẻ màn hình: mỗi người chia sẻ/xem mở một kết nối TCP riêng bắt đầu bằng
    // SCREEN|base64(JSON). Người chia sẻ gửi liên tục khung JPEG (ScreenFraming),
    // server chuyển cho mọi người đang xem cùng conversation. Mỗi conversation 1 người chia sẻ.
    public partial class Server
    {
        private readonly object screenLock = new();
        private readonly Dictionary<int, ScreenRoom> screenRooms = new();

        private sealed class ScreenRequest : Credentials
        {
            public int ConversationId { get; set; }
            public string Role { get; set; } = ""; // "share" hoặc "view"
        }

        private sealed class ScreenRoom(string sharerEmail)
        {
            public string SharerEmail { get; } = sharerEmail;
            public List<ScreenViewer> Viewers { get; } = new();
        }

        // Chỉ giữ khung mới nhất: người xem mạng chậm bị bỏ khung cũ thay vì làm chậm cả phòng.
        private sealed class ScreenViewer(Stream stream)
        {
            private readonly object gate = new();
            private byte[]? pending;
            private bool closed;

            public void Offer(byte[] frame) { lock (gate) { pending = frame; Monitor.Pulse(gate); } }
            public void Close() { lock (gate) { closed = true; Monitor.Pulse(gate); } }

            public void Run()
            {
                while (true)
                {
                    byte[] frame;
                    lock (gate)
                    {
                        while (pending == null && !closed) Monitor.Wait(gate);
                        if (closed) return;
                        frame = pending!;
                        pending = null;
                    }
                    ScreenFraming.WriteFrame(stream, frame);
                }
            }
        }

        private void HandleScreen(Socket client, Stream stream, StreamWriter writer, string payload)
        {
            ScreenRequest req;
            try { req = DecodePayload<ScreenRequest>(payload); }
            catch { writer.WriteLine("ERR|INVALID_INPUT"); return; }

            if (!ValidateCredentials(req.Email, req.Password) ||
                !CanJoinConversation(req.ConversationId, req.Email))
            {
                writer.WriteLine("ERR|DENIED");
                return;
            }

            string email = req.Email.Trim();
            if (req.Role == "share") ShareScreen(client, stream, writer, req.ConversationId, email);
            else if (req.Role == "view") ViewScreen(stream, writer, req.ConversationId);
            else writer.WriteLine("ERR|INVALID_INPUT");
        }

        private void ShareScreen(Socket client, Stream stream, StreamWriter writer, int conversationId, string email)
        {
            var room = new ScreenRoom(email);
            lock (screenLock)
            {
                if (screenRooms.TryGetValue(conversationId, out ScreenRoom? current))
                {
                    writer.WriteLine($"ERR|BUSY|{current.SharerEmail}");
                    return;
                }
                screenRooms[conversationId] = room;
            }

            writer.WriteLine("OK");
            DateTime startedAt = DateTime.UtcNow;
            AddMessage($"Conversation {conversationId}: {email} bắt đầu chia sẻ màn hình.");
            PushToMembers(conversationId, $"SCREEN_ON|{conversationId}|{email}");
            try
            {
                client.ReceiveTimeout = 15_000; // client treo thì giải phóng phòng
                byte[]? frame;
                while (!closing && (frame = ScreenFraming.ReadFrame(stream)) != null)
                {
                    ScreenViewer[] viewers;
                    lock (screenLock) viewers = room.Viewers.ToArray();
                    foreach (ScreenViewer viewer in viewers) viewer.Offer(frame);
                }
            }
            catch { /* người chia sẻ ngắt kết nối hoặc gửi khung hỏng */ }
            finally
            {
                ScreenViewer[] viewers;
                lock (screenLock)
                {
                    screenRooms.Remove(conversationId);
                    viewers = room.Viewers.ToArray();
                }
                foreach (ScreenViewer viewer in viewers) viewer.Close();
                PushToMembers(conversationId, $"SCREEN_OFF|{conversationId}|{email}");
                AddMessage($"Conversation {conversationId}: {email} dừng chia sẻ màn hình.");
                SaveScreenShareHistory(conversationId, email, DateTime.UtcNow - startedAt);
            }
        }

        // Ghi một tin vào lịch sử chat (người gửi = người chia sẻ) như tin thường, để ai mở lại cũng thấy.
        private void SaveScreenShareHistory(int conversationId, string email, TimeSpan duration)
        {
            try
            {
                string text = ScreenShareSummary(duration);
                var (messageId, sentAt) = SaveMessage(conversationId, email, text);
                PushToParticipants(conversationId, messageId,
                    $"MSG|{conversationId}|{email}|{FormatUtc(sentAt)}|{text}");
            }
            catch (Exception ex)
            {
                AddMessage("Không lưu được lịch sử chia sẻ màn hình: " + ex.Message);
            }
        }

        internal static string ScreenShareSummary(TimeSpan duration)
        {
            if (duration < TimeSpan.FromSeconds(1)) return "Đã chia sẻ màn hình (dưới 1 giây).";
            var parts = new List<string>();
            if (duration.Hours + duration.Days * 24 > 0) parts.Add($"{duration.Hours + duration.Days * 24} giờ");
            if (duration.Minutes > 0) parts.Add($"{duration.Minutes} phút");
            if (duration.Seconds > 0) parts.Add($"{duration.Seconds} giây");
            return $"Đã chia sẻ màn hình ({string.Join(" ", parts)}).";
        }

        private void ViewScreen(Stream stream, StreamWriter writer, int conversationId)
        {
            var viewer = new ScreenViewer(stream);
            ScreenRoom? room;
            lock (screenLock)
            {
                if (!screenRooms.TryGetValue(conversationId, out room))
                {
                    writer.WriteLine("ERR|NO_SHARE");
                    return;
                }
                room.Viewers.Add(viewer);
            }

            try
            {
                writer.WriteLine($"OK|{room.SharerEmail}");
                viewer.Run();
            }
            catch { /* người xem đóng cửa sổ */ }
            finally
            {
                lock (screenLock) room.Viewers.Remove(viewer);
            }
        }

        // Gửi một dòng tới mọi session đang online của các thành viên (không đánh dấu đã đọc).
        private void PushToMembers(int conversationId, string line)
        {
            List<string> members = GetMembers(conversationId);
            List<ChatSession> recipients;
            lock (sessionsLock)
                recipients = sessions
                    .Where(s => members.Contains(s.Email.Trim(), StringComparer.OrdinalIgnoreCase))
                    .ToList();
            foreach (ChatSession recipient in recipients) recipient.Send(line);
        }
    }
}
