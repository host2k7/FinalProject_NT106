using ChatProtocol;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Server
{
    public sealed record VoiceSession(string Email, object ConnectionKey, Action<string> Send);

    public sealed class VoiceCallManager : IDisposable
    {
        private enum CallState { Ringing, InCall }

        private sealed class ActiveCall
        {
            public required string CallId { get; init; }
            public required string CallerEmail { get; init; }
            public required VoiceSession CallerSession { get; init; }
            public required string CalleeEmail { get; init; }
            public VoiceSession? CalleeSession { get; set; }
            public CallState State { get; set; } = CallState.Ringing;
            public System.Threading.Timer? RingTimer { get; set; }
        }

        private static readonly TimeSpan RingTimeout = TimeSpan.FromSeconds(30);

        private readonly object _lock = new();
        private readonly Dictionary<string, ActiveCall> _calls = new();
        private readonly UdpVoiceRelay _relay;
        private readonly Func<string, string, bool> _areFriends;
        private readonly Func<string, IReadOnlyList<VoiceSession>> _getOnlineSessions;
        private readonly Action<string> _log;

        public VoiceCallManager(
            UdpVoiceRelay relay,
            Func<string, string, bool> areFriends,
            Func<string, IReadOnlyList<VoiceSession>> getOnlineSessions,
            Action<string> log)
        {
            _relay = relay;
            _areFriends = areFriends;
            _getOnlineSessions = getOnlineSessions;
            _log = log;
        }

        public bool HandleCommand(VoiceSession session, string line)
        {
            if (!line.StartsWith("CALL_", StringComparison.Ordinal))
                return false;

            int sep = line.IndexOf('|');
            if (sep <= 0)
            {
                session.Send($"{VoiceProtocol.EvtFailed}|INVALID");
                return true;
            }

            string cmd = line[..sep];
            string arg = line[(sep + 1)..].Trim();

            switch (cmd)
            {
                case VoiceProtocol.CmdInvite: HandleInvite(session, arg); break;
                case VoiceProtocol.CmdAccept: HandleAccept(session, arg); break;
                case VoiceProtocol.CmdReject: HandleReject(session, arg); break;
                case VoiceProtocol.CmdCancel: HandleCancel(session, arg); break;
                case VoiceProtocol.CmdEnd: HandleEnd(session, arg); break;
                default: session.Send($"{VoiceProtocol.EvtFailed}|INVALID"); break;
            }
            return true;
        }

        private void HandleInvite(VoiceSession caller, string calleeEmail)
        {
            if (string.IsNullOrWhiteSpace(calleeEmail) ||
                calleeEmail.Any(c => char.IsControl(c) || c == '|') ||
                SameEmail(caller.Email, calleeEmail))
            {
                caller.Send($"{VoiceProtocol.EvtFailed}|INVALID");
                return;
            }

            if (!_areFriends(caller.Email, calleeEmail))
            {
                caller.Send($"{VoiceProtocol.EvtFailed}|NOT_FRIENDS");
                return;
            }

            IReadOnlyList<VoiceSession> calleeSessions = _getOnlineSessions(calleeEmail);
            if (calleeSessions.Count == 0)
            {
                caller.Send($"{VoiceProtocol.EvtFailed}|OFFLINE");
                return;
            }

            ActiveCall call;
            lock (_lock)
            {
                if (IsUserBusyLocked(caller.Email))
                {
                    caller.Send($"{VoiceProtocol.EvtFailed}|ALREADY_IN_CALL");
                    return;
                }
                if (IsUserBusyLocked(calleeEmail))
                {
                    caller.Send($"{VoiceProtocol.EvtFailed}|BUSY");
                    return;
                }

                string callId = Guid.NewGuid().ToString("N");
                call = new ActiveCall
                {
                    CallId = callId,
                    CallerEmail = caller.Email,
                    CallerSession = caller,
                    CalleeEmail = calleeEmail
                };
                call.RingTimer = new System.Threading.Timer(
                    _ => OnRingTimeout(callId), null, RingTimeout, Timeout.InfiniteTimeSpan);
                _calls[callId] = call;
            }

            // Không gọi Send() bên trong lock để tránh deadlock.
            caller.Send($"{VoiceProtocol.EvtOutgoing}|{call.CallId}|{calleeEmail}");
            string incoming = $"{VoiceProtocol.EvtIncoming}|{call.CallId}|{caller.Email}";
            foreach (var s in calleeSessions) s.Send(incoming);
            _log($"[Call] {caller.Email} đang gọi {calleeEmail} ({call.CallId}).");
        }

        private void HandleAccept(VoiceSession callee, string callId)
        {
            ActiveCall? call;
            lock (_lock)
            {
                if (!_calls.TryGetValue(callId, out call) ||
                    call.State != CallState.Ringing ||
                    !SameEmail(call.CalleeEmail, callee.Email))
                {
                    callee.Send($"{VoiceProtocol.EvtEnded}|{callId}|INVALID");
                    return;
                }

                call.State = CallState.InCall;
                call.CalleeSession = callee;
                call.RingTimer?.Dispose();
                call.RingTimer = null;
            }

            Guid callerToken = Guid.NewGuid();
            Guid calleeToken = Guid.NewGuid();
            _relay.RegisterCall(call.CallId, callerToken, calleeToken);

            int codecId = (int)VoiceCodec.Pcm16kMono;
            call.CallerSession.Send(
                $"{VoiceProtocol.EvtAccepted}|{call.CallId}|{call.CalleeEmail}|{_relay.Port}|{callerToken:N}|{codecId}");
            callee.Send(
                $"{VoiceProtocol.EvtAccepted}|{call.CallId}|{call.CallerEmail}|{_relay.Port}|{calleeToken:N}|{codecId}");

            // Báo các cửa sổ đăng nhập khác của người nhận đóng popup chuông.
            NotifyOtherSessions(callee, $"{VoiceProtocol.EvtHandled}|{call.CallId}");
            _log($"[Call] Bắt đầu cuộc gọi {call.CallerEmail} <-> {call.CalleeEmail} ({call.CallId}).");
        }

        private void HandleReject(VoiceSession callee, string callId)
        {
            ActiveCall? call = RemoveCallIf(callId, c =>
                c.State == CallState.Ringing && SameEmail(c.CalleeEmail, callee.Email));
            if (call == null) return;

            call.CallerSession.Send($"{VoiceProtocol.EvtEnded}|{call.CallId}|REJECTED");
            callee.Send($"{VoiceProtocol.EvtEnded}|{call.CallId}|REJECTED");
            NotifyOtherSessions(callee, $"{VoiceProtocol.EvtHandled}|{call.CallId}");
            _log($"[Call] {callee.Email} từ chối cuộc gọi ({call.CallId}).");
        }

        private void HandleCancel(VoiceSession caller, string callId)
        {
            ActiveCall? call = RemoveCallIf(callId, c =>
                c.State == CallState.Ringing &&
                ReferenceEquals(c.CallerSession.ConnectionKey, caller.ConnectionKey));
            if (call == null) return;

            string ended = $"{VoiceProtocol.EvtEnded}|{call.CallId}|CANCELLED";
            caller.Send(ended);
            foreach (var s in _getOnlineSessions(call.CalleeEmail)) s.Send(ended);
            _log($"[Call] {caller.Email} hủy cuộc gọi ({call.CallId}).");
        }

        private void HandleEnd(VoiceSession user, string callId)
        {
            ActiveCall? call = RemoveCallIf(callId, c =>
                c.State == CallState.InCall &&
                (ReferenceEquals(c.CallerSession.ConnectionKey, user.ConnectionKey) ||
                 (c.CalleeSession != null && ReferenceEquals(c.CalleeSession.ConnectionKey, user.ConnectionKey))));
            if (call == null) return;

            _relay.UnregisterCall(call.CallId);
            string ended = $"{VoiceProtocol.EvtEnded}|{call.CallId}|ENDED";
            call.CallerSession.Send(ended);
            call.CalleeSession?.Send(ended);
            _log($"[Call] Kết thúc cuộc gọi {call.CallerEmail} <-> {call.CalleeEmail} ({call.CallId}).");
        }

        public void HandleSessionDisconnected(string email, object connectionKey)
        {
            var toNotify = new List<(ActiveCall Call, bool WasRinging)>();
            lock (_lock)
            {
                foreach (var call in _calls.Values.ToList())
                {
                    bool isCaller = ReferenceEquals(call.CallerSession.ConnectionKey, connectionKey);
                    bool isCalleeActive = call.CalleeSession != null &&
                                          ReferenceEquals(call.CalleeSession.ConnectionKey, connectionKey);
                    bool calleeAllOffline = call.State == CallState.Ringing &&
                                            SameEmail(call.CalleeEmail, email) &&
                                            _getOnlineSessions(email).Count == 0;

                    if (!isCaller && !isCalleeActive && !calleeAllOffline) continue;

                    _calls.Remove(call.CallId);
                    call.RingTimer?.Dispose();
                    call.RingTimer = null;
                    toNotify.Add((call, call.State == CallState.Ringing));
                }
            }

            foreach (var (call, wasRinging) in toNotify)
            {
                _relay.UnregisterCall(call.CallId);
                string ended = $"{VoiceProtocol.EvtEnded}|{call.CallId}|DISCONNECTED";
                call.CallerSession.Send(ended);
                if (wasRinging)
                    foreach (var s in _getOnlineSessions(call.CalleeEmail)) s.Send(ended);
                else
                    call.CalleeSession?.Send(ended);
                _log($"[Call] Đóng cuộc gọi do mất kết nối ({call.CallId}).");
            }
        }

        private void OnRingTimeout(string callId)
        {
            ActiveCall? call = RemoveCallIf(callId, c => c.State == CallState.Ringing);
            if (call == null) return;

            string ended = $"{VoiceProtocol.EvtEnded}|{call.CallId}|TIMEOUT";
            call.CallerSession.Send(ended);
            foreach (var s in _getOnlineSessions(call.CalleeEmail)) s.Send(ended);
            _log($"[Call] Hết thời gian đổ chuông ({call.CallId}).");
        }

        private ActiveCall? RemoveCallIf(string callId, Func<ActiveCall, bool> predicate)
        {
            lock (_lock)
            {
                if (!_calls.TryGetValue(callId, out var call) || !predicate(call))
                    return null;

                _calls.Remove(callId);
                call.RingTimer?.Dispose();
                call.RingTimer = null;
                return call;
            }
        }

        private bool IsUserBusyLocked(string email) =>
            _calls.Values.Any(c => SameEmail(c.CallerEmail, email) || SameEmail(c.CalleeEmail, email));

        private void NotifyOtherSessions(VoiceSession current, string line)
        {
            foreach (var s in _getOnlineSessions(current.Email))
            {
                if (!ReferenceEquals(s.ConnectionKey, current.ConnectionKey))
                    s.Send(line);
            }
        }

        private static bool SameEmail(string a, string b) =>
            string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        public void Dispose()
        {
            lock (_lock)
            {
                foreach (var call in _calls.Values)
                    call.RingTimer?.Dispose();
                _calls.Clear();
            }
        }
    }
}