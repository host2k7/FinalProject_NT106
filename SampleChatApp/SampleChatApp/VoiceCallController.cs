using ChatProtocol;
using System;

namespace SampleChatApp
{
    public enum VoiceCallState { Idle, Outgoing, Incoming, InCall }

    public sealed class VoiceCallController : IDisposable
    {
        private readonly string _serverHost;
        private readonly Action<string> _sendCommand;
        private readonly Func<string, string> _resolveName;

        private VoiceAudioEngine? _audio;
        private bool _cancelPending;
        private bool _acceptPending;

        public VoiceCallState State { get; private set; } = VoiceCallState.Idle;
        public bool IsAccepting => _acceptPending;
        public string ActiveCallId { get; private set; } = "";
        public string PeerEmail { get; private set; } = "";
        public string PeerDisplayName => PeerEmail.Length > 0 ? _resolveName(PeerEmail) : "";
        public DateTime? ConnectedAtUtc { get; private set; }

        public bool IsMicMuted => _audio?.IsMicMuted ?? false;
        public bool IsSpeakerMuted => _audio?.IsSpeakerMuted ?? false;

        public event Action? StateChanged;
        public event Action<string>? Notice;

        public VoiceCallController(
            string serverHost,
            Action<string> sendCommand,
            Func<string, string> resolveName)
        {
            _serverHost = serverHost;
            _sendCommand = sendCommand;
            _resolveName = resolveName;
        }

        public void StartCall(string peerEmail)
        {
            if (State != VoiceCallState.Idle)
            {
                Notice?.Invoke("Bạn đang trong một cuộc gọi khác.");
                return;
            }

            ActiveCallId = "";
            PeerEmail = peerEmail;
            ConnectedAtUtc = null;
            _cancelPending = false;
            _acceptPending = false;
            State = VoiceCallState.Outgoing;
            StateChanged?.Invoke();

            try { _sendCommand($"{VoiceProtocol.CmdInvite}|{peerEmail}"); }
            catch
            {
                ResetState();
                Notice?.Invoke("Không gửi được yêu cầu gọi tới server.");
            }
        }

        public void AcceptCall()
        {
            if (State != VoiceCallState.Incoming || ActiveCallId.Length == 0 || _acceptPending) return;
            _acceptPending = true;
            StateChanged?.Invoke();
            try { _sendCommand($"{VoiceProtocol.CmdAccept}|{ActiveCallId}"); }
            catch
            {
                ResetState();
                Notice?.Invoke("Không gửi được phản hồi tới server.");
            }
        }

        public void EndOrReject()
        {
            switch (State)
            {
                case VoiceCallState.Incoming when ActiveCallId.Length > 0:
                    try { _sendCommand($"{VoiceProtocol.CmdReject}|{ActiveCallId}"); } catch { }
                    ResetState();
                    break;
                case VoiceCallState.Outgoing:
                    if (ActiveCallId.Length > 0)
                        try { _sendCommand($"{VoiceProtocol.CmdCancel}|{ActiveCallId}"); } catch { }
                    else
                        _cancelPending = true; // hủy ngay khi nhận CALL_OUTGOING
                    ResetState();
                    break;
                case VoiceCallState.InCall when ActiveCallId.Length > 0:
                    try { _sendCommand($"{VoiceProtocol.CmdEnd}|{ActiveCallId}"); } catch { }
                    ResetState();
                    break;
            }
        }

        public void ToggleMic()
        {
            if (_audio == null) return;
            _audio.IsMicMuted = !_audio.IsMicMuted;
            StateChanged?.Invoke();
        }

        public void ToggleSpeaker()
        {
            if (_audio == null) return;
            _audio.IsSpeakerMuted = !_audio.IsSpeakerMuted;
            StateChanged?.Invoke();
        }

        public void HandleServerLine(string line)
        {
            string[] parts = line.Split('|');
            if (parts.Length < 2) return;

            switch (parts[0])
            {
                case VoiceProtocol.EvtOutgoing when parts.Length >= 3:
                    if (_cancelPending)
                    {
                        _cancelPending = false;
                        _sendCommand($"{VoiceProtocol.CmdCancel}|{parts[1]}");
                        return;
                    }
                    if (State == VoiceCallState.Outgoing)
                    {
                        ActiveCallId = parts[1];
                        PeerEmail = parts[2];
                        StateChanged?.Invoke();
                    }
                    break;

                case VoiceProtocol.EvtIncoming when parts.Length >= 3:
                    if (State != VoiceCallState.Idle) return;
                    ActiveCallId = parts[1];
                    PeerEmail = parts[2];
                    State = VoiceCallState.Incoming;
                    StateChanged?.Invoke();
                    break;

                case VoiceProtocol.EvtAccepted when parts.Length >= 6:
                    if (State is not (VoiceCallState.Outgoing or VoiceCallState.Incoming)) return;
                    if (parts[1] != ActiveCallId) return;
                    if (!int.TryParse(parts[3], out int udpPort) ||
                        !Guid.TryParse(parts[4], out Guid token) ||
                        !byte.TryParse(parts[5], out byte codecByte))
                    {
                        EndOrReject();
                        Notice?.Invoke("Dữ liệu kết nối âm thanh không hợp lệ.");
                        return;
                    }
                    _acceptPending = false;
                    StartAudio(parts[2], udpPort, token, (VoiceCodec)codecByte);
                    break;

                case VoiceProtocol.EvtEnded when parts.Length >= 3:
                    if (parts[1] != ActiveCallId) return;
                    string reason = parts[2];
                    ResetState();
                    Notice?.Invoke(VoiceProtocol.ReasonText(reason));
                    break;

                case VoiceProtocol.EvtHandled when parts.Length >= 2:
                    if (State == VoiceCallState.Incoming && parts[1] == ActiveCallId)
                        ResetState();
                    break;

                case VoiceProtocol.EvtFailed:
                    if (State == VoiceCallState.Outgoing && ActiveCallId.Length == 0)
                    {
                        ResetState();
                        Notice?.Invoke(VoiceProtocol.ReasonText(parts[1]));
                    }
                    break;
            }
        }

        private void StartAudio(string peerEmail, int udpPort, Guid token, VoiceCodec codec)
        {
            try
            {
                _audio?.Dispose();
                _audio = new VoiceAudioEngine(_serverHost, udpPort, token, codec);
                _audio.Start();
                PeerEmail = peerEmail;
                ConnectedAtUtc = DateTime.UtcNow;
                State = VoiceCallState.InCall;
                StateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                try { _sendCommand($"{VoiceProtocol.CmdEnd}|{ActiveCallId}"); } catch { }
                ResetState();
                Notice?.Invoke("Không mở được thiết bị âm thanh: " + ex.Message);
            }
        }

        private void ResetState()
        {
            _audio?.Dispose();
            _audio = null;
            ActiveCallId = "";
            PeerEmail = "";
            ConnectedAtUtc = null;
            _acceptPending = false;
            State = VoiceCallState.Idle;
            StateChanged?.Invoke();
        }

        public void Dispose()
        {
            if (State != VoiceCallState.Idle)
            {
                try { EndOrReject(); } catch { }
            }
            ResetState();
        }
    }
}