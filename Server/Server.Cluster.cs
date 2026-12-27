using ChatProtocol;
using StackExchange.Redis;
using System.Net.Sockets;
using System.Text.Json;

namespace Server
{
    // Chạy nhiều server qua Redis pub/sub. Không đặt CHATAPP_REDIS thì chạy một server như cũ.
    // CHATAPP_ROLE=media: node giữ cuộc gọi thoại và chia sẻ màn hình (đúng một node).
    // Mọi loại thông điệp đi chung một kênh để giữ thứ tự.
    public partial class Server
    {
        private sealed record Bus(string Type, string Node)
        {
            public List<string>? Members { get; init; }
            public int ConversationId { get; init; }
            public long MessageId { get; init; }
            public string? Line { get; init; }
            public string? SessionId { get; init; }
            public string? Email { get; init; }
            public Dictionary<string, string>? Sessions { get; init; } // sessionId -> email
            public Dictionary<int, string>? Calls { get; init; }       // groupId -> callId
        }

        private sealed record RemoteNode(DateTime SeenAt, Dictionary<string, string> Sessions);

        private static readonly RedisChannel BusChannel = RedisChannel.Literal("chatapp:bus");
        private static readonly TimeSpan NodeTimeout = TimeSpan.FromSeconds(15);
        private readonly string nodeId = Guid.NewGuid().ToString("N");
        private readonly object clusterLock = new();
        private readonly object presenceLock = new();
        private readonly Dictionary<string, RemoteNode> remoteNodes = new();
        private readonly Dictionary<string, VoiceSession> remoteSessions = new();
        private Dictionary<int, string> remoteCalls = new();
        private DateTime mediaSeenAt;
        private ConnectionMultiplexer? redis;
        private System.Threading.Timer? heartbeat;
        private bool mediaRole;

        private bool IsMediaNode => redis == null || mediaRole;

        private void StartCluster()
        {
            string? config = Environment.GetEnvironmentVariable("CHATAPP_REDIS");
            if (string.IsNullOrWhiteSpace(config)) return;

            mediaRole = Environment.GetEnvironmentVariable("CHATAPP_ROLE") == "media";
            redis = ConnectionMultiplexer.Connect(config);
            redis.GetSubscriber().Subscribe(BusChannel).OnMessage(message =>
            {
                try
                {
                    Bus? bus = JsonSerializer.Deserialize<Bus>(secureBus!.Open(message.Message.ToString()));
                    if (bus != null) OnBus(bus);
                }
                catch (Exception ex) { AddMessage("Lỗi xử lý tin từ Redis: " + ex.Message); }
            });
            heartbeat = new System.Threading.Timer(_ => Heartbeat(), null,
                TimeSpan.Zero, TimeSpan.FromSeconds(5));
            AddMessage($"Đã nối Redis, vai trò: {(mediaRole ? "media" : "app")}.");
        }

        private void StopCluster()
        {
            heartbeat?.Dispose();
            redis?.Dispose();
            redis = null;
        }

        private bool Send(Bus bus)
        {
            if (redis == null) return false;
            try
            {
                redis.GetSubscriber().Publish(BusChannel, secureBus!.Seal(JsonSerializer.Serialize(bus)));
                return true;
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException or ObjectDisposedException)
            {
                AddMessage("Lỗi gửi qua Redis: " + ex.Message);
                return false;
            }
        }

        // Gửi một dòng tới mọi session của các thành viên, trên mọi server.
        private void Publish(List<string> members, int conversationId, long messageId, string line)
        {
            var bus = new Bus("push", nodeId)
            {
                Members = members, ConversationId = conversationId, MessageId = messageId, Line = line
            };
            if (!Send(bus)) DeliverLocal(bus);
        }

        // Đóng mọi phiên chat của một tài khoản, trên mọi server.
        private void DisconnectUser(string email)
        {
            if (!Send(new Bus("kick", nodeId) { Email = email })) CloseSessions(email);
        }

        private void CloseSessions(string email)
        {
            ChatSession[] active;
            lock (sessionsLock)
                active = sessions.Where(s => string.Equals(s.Email.Trim(), email,
                    StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (ChatSession session in active)
                try { session.Socket.Shutdown(SocketShutdown.Both); session.Socket.Close(); } catch { }
        }

        private void OnBus(Bus bus)
        {
            switch (bus.Type)
            {
                case "push":
                    DeliverLocal(bus);
                    break;
                case "kick":
                    CloseSessions(bus.Email!);
                    break;
                case "session": // media trả lời một session cụ thể
                    ChatSession? target;
                    lock (sessionsLock) target = sessions.FirstOrDefault(s => s.Id == bus.SessionId);
                    target?.Send(bus.Line!);
                    break;
                case "calls" when bus.Node != nodeId:
                    lock (clusterLock) { remoteCalls = bus.Calls!; mediaSeenAt = DateTime.UtcNow; }
                    break;
                case "presence" when mediaRole && bus.Node != nodeId:
                    UpdatePresence(bus.Node, bus.Sessions!);
                    break;
                case "voice" when mediaRole && voiceCalls != null:
                    voiceCalls.HandleCommand(RemoteSession(bus.SessionId!, bus.Email!), bus.Line!);
                    PublishCalls();
                    break;
            }
        }

        // MessageId > 0: ai đang mở đúng phòng thì tính là đã đọc.
        private void DeliverLocal(Bus bus)
        {
            List<ChatSession> recipients;
            List<string> viewers;
            lock (sessionsLock)
            {
                recipients = sessions
                    .Where(s => bus.Members!.Contains(s.Email.Trim(), StringComparer.OrdinalIgnoreCase))
                    .ToList();
                viewers = recipients.Where(s => s.ConversationId == bus.ConversationId)
                    .Select(s => s.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            if (bus.MessageId > 0)
                foreach (string viewer in viewers)
                    MarkRead(bus.ConversationId, viewer, bus.MessageId);
            foreach (ChatSession recipient in recipients)
                recipient.Send(bus.Line!);
        }

        private void PublishPresence()
        {
            if (redis == null || mediaRole) return;
            lock (presenceLock)
            {
                Dictionary<string, string> snapshot;
                lock (sessionsLock) snapshot = sessions.ToDictionary(s => s.Id, s => s.Email.Trim());
                Send(new Bus("presence", nodeId) { Sessions = snapshot });
            }
        }

        private void PublishCalls()
        {
            if (mediaRole && voiceCalls != null)
                Send(new Bus("calls", nodeId) { Calls = voiceCalls.GetGroupCalls() });
        }

        private string? GetActiveGroupCall(int groupId)
        {
            if (voiceCalls != null) return voiceCalls.GetGroupCallId(groupId);
            lock (clusterLock) return remoteCalls.GetValueOrDefault(groupId);
        }

        private bool ForwardVoiceCommand(ChatSession session, string line)
        {
            lock (clusterLock)
                if (DateTime.UtcNow - mediaSeenAt > NodeTimeout) return false; // media đang chết
            return Send(new Bus("voice", nodeId)
            {
                SessionId = session.Id, Email = session.Email, Line = line
            });
        }

        // Cùng một session phải luôn dùng cùng một ConnectionKey.
        private VoiceSession RemoteSession(string sessionId, string email)
        {
            lock (clusterLock)
            {
                if (!remoteSessions.TryGetValue(sessionId, out VoiceSession? session))
                {
                    session = new VoiceSession(email, new object(),
                        line => Send(new Bus("session", nodeId) { SessionId = sessionId, Line = line }));
                    remoteSessions[sessionId] = session;
                }
                return session;
            }
        }

        private IReadOnlyList<VoiceSession> GetRemoteVoiceSessions(string email)
        {
            List<KeyValuePair<string, string>> matches;
            lock (clusterLock)
                matches = remoteNodes.Values.SelectMany(n => n.Sessions)
                    .Where(p => string.Equals(p.Value, email.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();
            return matches.Select(p => RemoteSession(p.Key, p.Value)).ToList();
        }

        private void UpdatePresence(string node, Dictionary<string, string> current)
        {
            var gone = new List<VoiceSession>();
            lock (clusterLock)
            {
                if (remoteNodes.TryGetValue(node, out RemoteNode? old))
                    foreach (string id in old.Sessions.Keys.Where(id => !current.ContainsKey(id)))
                        if (remoteSessions.Remove(id, out VoiceSession? session)) gone.Add(session);
                remoteNodes[node] = new RemoteNode(DateTime.UtcNow, current);
            }
            EndCallsOf(gone);
        }

        private void EndCallsOf(List<VoiceSession> gone)
        {
            if (gone.Count == 0 || voiceCalls == null) return;
            foreach (VoiceSession session in gone)
                voiceCalls.HandleSessionDisconnected(session.Email, session.ConnectionKey);
            PublishCalls();
        }

        // App báo còn sống; media báo trạng thái cuộc gọi và dọn node đã chết.
        private void Heartbeat()
        {
            try
            {
                if (!mediaRole) { PublishPresence(); return; }
                var gone = new List<VoiceSession>();
                lock (clusterLock)
                {
                    foreach (var pair in remoteNodes.ToArray())
                    {
                        if (DateTime.UtcNow - pair.Value.SeenAt <= NodeTimeout) continue;
                        remoteNodes.Remove(pair.Key);
                        foreach (string id in pair.Value.Sessions.Keys)
                            if (remoteSessions.Remove(id, out VoiceSession? session)) gone.Add(session);
                    }
                }
                EndCallsOf(gone);
                PublishCalls();
            }
            catch (Exception ex) { AddMessage("Lỗi heartbeat: " + ex.Message); }
        }
    }
}
