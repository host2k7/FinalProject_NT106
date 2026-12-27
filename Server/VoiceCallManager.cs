using ChatProtocol;

namespace Server
{
    public sealed record VoiceSession(string Email, object ConnectionKey, Action<string> Send);

    // Quản lý vòng đời cuộc gọi 1-1 và nhóm. Mọi thay đổi trạng thái đi qua gate.
    public sealed class VoiceCallManager : IDisposable
    {
        private sealed record Participant(VoiceSession Session, Guid Token);

        private sealed class Call
        {
            public string Id { get; } = Guid.NewGuid().ToString("N");
            public int? GroupId { get; init; }
            public VoiceSession? Caller { get; init; }
            public string CalleeEmail { get; init; } = "";
            public bool Ringing { get; set; }
            public System.Threading.Timer? Timer { get; set; }
            public Dictionary<string, Participant> Participants { get; } =
                new(StringComparer.OrdinalIgnoreCase);
        }

        private readonly object gate = new();
        private readonly Dictionary<string, Call> calls = new();
        private readonly UdpVoiceRelay relay;
        private readonly Func<string, string, bool> areFriends;
        private readonly Func<string, IReadOnlyList<VoiceSession>> online;
        private readonly Func<int, IReadOnlyList<string>> groupMembers;
        private readonly Action<string> log;
        private bool disposed;

        public VoiceCallManager(UdpVoiceRelay relay, Func<string, string, bool> areFriends,
            Func<string, IReadOnlyList<VoiceSession>> online,
            Func<int, IReadOnlyList<string>> groupMembers, Action<string> log)
        {
            this.relay = relay;
            this.areFriends = areFriends;
            this.online = online;
            this.groupMembers = groupMembers;
            this.log = log;
        }

        public string? GetGroupCallId(int groupId)
        {
            lock (gate) return calls.Values.FirstOrDefault(c => c.GroupId == groupId)?.Id;
        }

        public bool IsGroupActive(int groupId) => GetGroupCallId(groupId) != null;

        public Dictionary<int, string> GetGroupCalls()
        {
            lock (gate)
                return calls.Values.Where(c => c.GroupId.HasValue)
                    .ToDictionary(c => c.GroupId!.Value, c => c.Id);
        }

        public bool HandleCommand(VoiceSession session, string line)
        {
            if (!line.StartsWith("CALL_", StringComparison.Ordinal)) return false;
            int separator = line.IndexOf('|');
            if (separator < 0) { Fail(session, "INVALID"); return true; }
            string command = line[..separator];
            string argument = line[(separator + 1)..].Trim();
            switch (command)
            {
                case VoiceProtocol.CmdInvite: Invite(session, argument); break;
                case VoiceProtocol.CmdAccept: Accept(session, argument); break;
                case VoiceProtocol.CmdReject: Reject(session, argument); break;
                case VoiceProtocol.CmdCancel: Cancel(session, argument); break;
                case VoiceProtocol.CmdEnd: Leave(session, argument); break;
                case "CALL_GROUP_JOIN":
                    string[] groupArgs = argument.Split('|');
                    if (groupArgs.Length is 1 or 2 && int.TryParse(groupArgs[0], out int groupId))
                        JoinGroup(session, groupId, groupArgs.Length == 2 ? groupArgs[1] : null);
                    else Fail(session, "INVALID");
                    break;
                default: Fail(session, "INVALID"); break;
            }
            return true;
        }

        private void Invite(VoiceSession caller, string email)
        {
            if (string.IsNullOrWhiteSpace(email) || email.Any(c => char.IsControl(c) || c == '|') ||
                Same(caller.Email, email)) { Fail(caller, "INVALID"); return; }
            if (!areFriends(caller.Email, email)) { Fail(caller, "NOT_FRIENDS"); return; }
            var recipients = online(email);
            if (recipients.Count == 0) { Fail(caller, "OFFLINE"); return; }

            Call? call = null;
            string? error = null;
            lock (gate)
            {
                if (disposed) error = "INVALID";
                else if (Busy(caller.Email)) error = "ALREADY_IN_CALL";
                else if (Busy(email)) error = "BUSY";
                else
                {
                    call = new Call { Caller = caller, CalleeEmail = email, Ringing = true };
                    string id = call.Id;
                    calls.Add(id, call);
                    call.Timer = new System.Threading.Timer(_ => Timeout(id), null,
                        TimeSpan.FromSeconds(30), System.Threading.Timeout.InfiniteTimeSpan);
                }
            }
            if (error != null) { Fail(caller, error); return; }
            caller.Send($"{VoiceProtocol.EvtOutgoing}|{call!.Id}|{email}");
            foreach (var recipient in recipients)
                recipient.Send($"{VoiceProtocol.EvtIncoming}|{call.Id}|{caller.Email}");
        }

        private void Accept(VoiceSession callee, string id)
        {
            Call? call;
            Guid callerToken = Guid.NewGuid(), calleeToken = Guid.NewGuid();
            lock (gate)
            {
                if (!calls.TryGetValue(id, out call) || !call.Ringing ||
                    !Same(call.CalleeEmail, callee.Email)) return;
                call.Ringing = false;
                call.Timer?.Dispose();
                call.Timer = null;
                Add(call, call.Caller!, callerToken);
                Add(call, callee, calleeToken);
            }
            Accepted(call.Caller!, id, callee.Email, callerToken);
            Accepted(callee, id, call.Caller!.Email, calleeToken);
            foreach (var other in online(callee.Email))
                if (!ReferenceEquals(other.ConnectionKey, callee.ConnectionKey))
                    other.Send($"{VoiceProtocol.EvtHandled}|{id}");
        }

        private void JoinGroup(VoiceSession session, int groupId, string? expectedCallId)
        {
            var members = groupMembers(groupId);
            if (!members.Any(m => Same(m, session.Email))) { Fail(session, "NOT_FRIENDS"); return; }

            Call? call = null;
            Guid token = Guid.NewGuid();
            bool created = false;
            string? error = null;
            lock (gate)
            {
                if (disposed) error = "INVALID";
                else if (Busy(session.Email)) error = "ALREADY_IN_CALL";
                else
                {
                    call = calls.Values.FirstOrDefault(c => c.GroupId == groupId);
                    if (expectedCallId != null && (call == null || call.Id != expectedCallId))
                        error = "CALL_NOT_ACTIVE";
                    else
                    {
                        if (call == null)
                        {
                            call = new Call { GroupId = groupId };
                            calls.Add(call.Id, call);
                            created = true;
                        }
                        Add(call, session, token);
                    }
                }
            }
            if (error != null) { Fail(session, error); return; }
            session.Send($"CALL_GROUP_JOINED|{call!.Id}|{groupId}|{relay.Port}|{token:N}|{(byte)VoiceCodec.Pcm16kMono}");
            if (created) NotifyGroup(members, "", $"CALL_GROUP_AVAILABLE|{groupId}|{call.Id}");
            log($"[Call] {session.Email} vào cuộc gọi nhóm {groupId}.");
        }

        private void Add(Call call, VoiceSession session, Guid token)
        {
            relay.AddParticipant(call.Id, token);
            call.Participants.Add(session.Email, new Participant(session, token));
        }

        private void Accepted(VoiceSession session, string id, string peer, Guid token) =>
            session.Send($"{VoiceProtocol.EvtAccepted}|{id}|{peer}|{relay.Port}|{token:N}|{(byte)VoiceCodec.Pcm16kMono}");

        private void Reject(VoiceSession session, string id) =>
            FinishRinging(id, c => Same(c.CalleeEmail, session.Email), "REJECTED", session);

        private void Cancel(VoiceSession session, string id) =>
            FinishRinging(id, c => ReferenceEquals(c.Caller?.ConnectionKey, session.ConnectionKey), "CANCELLED", session);

        private void Timeout(string id) => FinishRinging(id, _ => true, "TIMEOUT", null);

        private void FinishRinging(string id, Func<Call, bool> allowed, string reason, VoiceSession? actor)
        {
            Call? call;
            lock (gate)
            {
                if (!calls.TryGetValue(id, out call) || !call.Ringing || !allowed(call)) return;
                calls.Remove(id);
                call.Timer?.Dispose();
            }
            string line = $"{VoiceProtocol.EvtEnded}|{id}|{reason}";
            call.Caller!.Send(line);
            foreach (var recipient in online(call.CalleeEmail)) recipient.Send(line);
        }

        private void Leave(VoiceSession session, string id)
        {
            Call? call;
            List<VoiceSession> notify;
            bool groupClosed = false;
            lock (gate)
            {
                if (!calls.TryGetValue(id, out call) ||
                    !call.Participants.TryGetValue(session.Email, out Participant? participant) ||
                    !ReferenceEquals(participant.Session.ConnectionKey, session.ConnectionKey)) return;
                if (call.GroupId.HasValue)
                {
                    call.Participants.Remove(session.Email);
                    relay.RemoveParticipant(participant.Token);
                    groupClosed = call.Participants.Count == 0;
                    if (groupClosed) { calls.Remove(id); relay.UnregisterCall(id); }
                    notify = new List<VoiceSession> { session };
                }
                else
                {
                    calls.Remove(id);
                    relay.UnregisterCall(id);
                    notify = call.Participants.Values.Select(p => p.Session).ToList();
                }
            }
            foreach (var recipient in notify) recipient.Send($"{VoiceProtocol.EvtEnded}|{id}|ENDED");
            if (groupClosed && call.GroupId is int groupId)
                NotifyGroup(groupMembers(groupId), "", $"CALL_GROUP_CLOSED|{groupId}|{id}");
        }

        public void HandleSessionDisconnected(string email, object connectionKey)
        {
            string[] active;
            string[] ringing;
            lock (gate)
            {
                active = calls.Values.Where(c => c.Participants.Values.Any(p =>
                    ReferenceEquals(p.Session.ConnectionKey, connectionKey))).Select(c => c.Id).ToArray();
                ringing = calls.Values.Where(c => c.Ringing &&
                    ReferenceEquals(c.Caller?.ConnectionKey, connectionKey)).Select(c => c.Id).ToArray();
            }
            var session = new VoiceSession(email, connectionKey, _ => { });
            foreach (string id in active) Leave(session, id);
            foreach (string id in ringing) Cancel(session, id);
        }

        private bool Busy(string email) => calls.Values.Any(c =>
            c.Participants.ContainsKey(email.Trim()) ||
            (c.Ringing && (Same(c.Caller!.Email, email) || Same(c.CalleeEmail, email))));

        private void NotifyGroup(IEnumerable<string> members, string except, string line)
        {
            foreach (string member in members)
                if (!Same(member, except))
                    foreach (var session in online(member)) session.Send(line);
        }

        private static bool Same(string a, string b) =>
            string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        private static void Fail(VoiceSession session, string reason) =>
            session.Send($"{VoiceProtocol.EvtFailed}|{reason}");

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                foreach (Call call in calls.Values)
                {
                    call.Timer?.Dispose();
                    relay.UnregisterCall(call.Id);
                }
                calls.Clear();
            }
        }
    }
}



