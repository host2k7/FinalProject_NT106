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

        private void StartVoiceService()
        {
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
            if (voiceCalls == null) return false;
            return voiceCalls.HandleCommand(ToVoiceSession(session), line);
        }

        private void HandleVoiceDisconnect(ChatSession session)
        {
            voiceCalls?.HandleSessionDisconnected(session.Email, session);
        }

        private IReadOnlyList<VoiceSession> GetOnlineVoiceSessions(string email)
        {
            lock (sessionsLock)
            {
                return sessions
                    .Where(s => string.Equals(s.Email.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Select(ToVoiceSession)
                    .ToList();
            }
        }

        private static VoiceSession ToVoiceSession(ChatSession session) =>
            new(session.Email, session, session.Send);
    }
}

