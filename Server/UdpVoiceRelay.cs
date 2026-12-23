using ChatProtocol;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Server
{
    public sealed class UdpVoiceRelay : IDisposable
    {
        private const int SioUdpConnReset = unchecked((int)0x9800000C);
        //log kiểm tra xem server có nhận UDP không
        private int _recvAudio, _relayed, _dropped;
        private sealed class RelayEntry
        {
            public Guid PeerToken { get; init; }
            public IPEndPoint? EndPoint { get; set; }
        }

        private readonly object _lock = new();
        private readonly Dictionary<Guid, RelayEntry> _endpoints = new();
        private readonly Dictionary<string, (Guid A, Guid B)> _calls = new();
        private readonly UdpClient _udp;
        private readonly Thread _receiveThread;
        private volatile bool _stopped;

        public int Port { get; }

        public UdpVoiceRelay(int port = VoiceProtocol.DefaultUdpPort)
        {
            Port = port;
            _udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            // Tránh lỗi ICMP 10054 làm gián đoạn vòng lặp nhận trên Windows.
            try { _udp.Client.IOControl(SioUdpConnReset, new byte[] { 0 }, null); } catch { }

            _receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "UdpVoiceRelay" };
            _receiveThread.Start();
        }

        public void RegisterCall(string callId, Guid callerToken, Guid calleeToken)
        {
            lock (_lock)
            {
                _calls[callId] = (callerToken, calleeToken);
                _endpoints[callerToken] = new RelayEntry { PeerToken = calleeToken };
                _endpoints[calleeToken] = new RelayEntry { PeerToken = callerToken };
            }
        }

        public void UnregisterCall(string callId)
        {
            lock (_lock)
            {
                if (!_calls.Remove(callId, out var pair)) return;
                _endpoints.Remove(pair.A);
                _endpoints.Remove(pair.B);
            }
        }

        private void ReceiveLoop()
        {
            IPEndPoint remote = new(IPAddress.Any, 0);
            while (!_stopped)
            {
                try
                {
                    byte[] data = _udp.Receive(ref remote);
                    if (!VoicePacket.TryParseHeader(
                        data, out var type, out var token, out _, out _, out int payloadLen))
                    {
                        System.Diagnostics.Debug.WriteLine("[RELAY] Bad header");
                        continue;
                    }

                    IPEndPoint? targetEndPoint = null;
                    lock (_lock)
                    {
                        if (!_endpoints.TryGetValue(token, out var sender)) {
                            System.Diagnostics.Debug.WriteLine($"[RELAY] Unknown token {token}");
                            continue;
                        }

                        sender.EndPoint = new IPEndPoint(remote.Address, remote.Port);
                        if (type != VoicePacketType.Audio)
                        {
                            System.Diagnostics.Debug.WriteLine($"[RELAY] KeepAlive from {remote}");
                            continue;
                        }
                        if (_endpoints.TryGetValue(sender.PeerToken, out var peer))
                            targetEndPoint = peer.EndPoint;
                    }

                    if (targetEndPoint != null)
                    {
                        VoicePacket.ClearToken(data);
                        _udp.Send(data, VoicePacket.HeaderSize + payloadLen, targetEndPoint);
                        int n = Interlocked.Increment(ref _relayed);
                        if (n % 50 == 1)
                            System.Diagnostics.Debug.WriteLine($"[RELAY] Relayed={n} -> {targetEndPoint} len={payloadLen}");
                    }
                }
                catch (SocketException) { if (_stopped) break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[RELAY ERR] " + ex.Message); }
            }
        }

        public void Dispose()
        {
            _stopped = true;
            try { _udp.Close(); } catch { }
            _udp.Dispose();
            lock (_lock)
            {
                _endpoints.Clear();
                _calls.Clear();
            }
        }
    }
}