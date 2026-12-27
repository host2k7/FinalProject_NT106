using ChatProtocol;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Server
{
    public partial class Server
    {
        private UdpVoiceRelay? voiceRelay;
        private VoiceCallManager? voiceCalls;

        // Một server: chạy như cũ. Nhiều server: chỉ node "media" giữ cuộc gọi và UDP relay,
        // các node khác chuyển lệnh CALL_* sang node đó qua Redis.
        private void StartVoiceService()
        {
            if (!IsMediaNode) return;
            voiceRelay = new UdpVoiceRelay(VoiceProtocol.DefaultUdpPort);
            voiceCalls = new VoiceCallManager(
                voiceRelay,
                AreAcceptedFriends,
                GetOnlineVoiceSessions,
                GetGroupCallMembers,
                AddMessage);
            AddMessage($"Voice relay đang lắng nghe UDP port {voiceRelay.Port}.");
        }

        private void StopVoiceService()
        {
            voiceCalls?.Dispose();
            voiceRelay?.Dispose();
            voiceCalls = null;
            voiceRelay = null;
        }

        private bool HandleVoiceCommand(ChatSession session, string line)
        {
            if (!line.StartsWith("CALL_", StringComparison.Ordinal)) return false;
            if (voiceCalls != null)
            {
                voiceCalls.HandleCommand(ToVoiceSession(session), line);
                PublishCalls();
            }
            else if (!ForwardVoiceCommand(session, line))
                session.Send($"{VoiceProtocol.EvtFailed}|INVALID");
            return true;
        }

        // Node khác không cần báo gì thêm: media thấy session biến mất khỏi danh sách online.
        private void HandleVoiceDisconnect(ChatSession session)
        {
            if (voiceCalls == null) return;
            voiceCalls.HandleSessionDisconnected(session.Email, session);
            PublishCalls();
        }

        private IReadOnlyList<VoiceSession> GetOnlineVoiceSessions(string email)
        {
            List<VoiceSession> found;
            lock (sessionsLock)
            {
                found = sessions
                    .Where(s => string.Equals(s.Email.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Select(ToVoiceSession)
                    .ToList();
            }
            found.AddRange(GetRemoteVoiceSessions(email));
            return found;
        }

        private static VoiceSession ToVoiceSession(ChatSession session) =>
            new(session.Email, session, session.Send);
    }
}

