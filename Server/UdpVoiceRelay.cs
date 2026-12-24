using ChatProtocol;
using System.Net;
using System.Net.Sockets;

namespace Server
{
    // Mỗi người có token riêng. StreamId công khai dùng để trộn âm thanh ở client.
    public sealed class UdpVoiceRelay : IDisposable
    {
        private sealed class Endpoint
        {
            public required string CallId { get; init; }
            public Guid StreamId { get; } = Guid.NewGuid();
            public IPEndPoint? Address { get; set; }
        }

        private readonly object gate = new();
        private readonly Dictionary<Guid, Endpoint> endpoints = new();
        private readonly UdpClient udp;
        private readonly Thread receiver;
        private volatile bool stopped;

        public int Port { get; }

        public UdpVoiceRelay(int port = VoiceProtocol.DefaultUdpPort)
        {
            udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            Port = port;
            // Windows có thể báo ICMP khi một client đã ngắt kết nối.
            try { udp.Client.IOControl(unchecked((int)0x9800000C), new byte[] { 0 }, null); } catch { }
            receiver = new Thread(ReceiveLoop) { IsBackground = true, Name = "VoiceRelay" };
            receiver.Start();
        }

        public void AddParticipant(string callId, Guid token)
        {
            lock (gate) endpoints.Add(token, new Endpoint { CallId = callId });
        }

        public void RemoveParticipant(Guid token)
        {
            lock (gate) endpoints.Remove(token);
        }

        public void UnregisterCall(string callId)
        {
            lock (gate)
            {
                foreach (Guid token in endpoints.Where(p => p.Value.CallId == callId)
                             .Select(p => p.Key).ToArray())
                    endpoints.Remove(token);
            }
        }

        private void ReceiveLoop()
        {
            IPEndPoint remote = new(IPAddress.Any, 0);
            while (!stopped)
            {
                try
                {
                    byte[] packet = udp.Receive(ref remote);
                    if (!VoicePacket.TryParseHeader(packet, out var type, out Guid token,
                        out _, out var codec, out int length) || codec != VoiceCodec.Pcm16kMono)
                        continue;

                    IPEndPoint[] targets;
                    Guid streamId;
                    lock (gate)
                    {
                        if (!endpoints.TryGetValue(token, out Endpoint? sender)) continue;
                        sender.Address = new IPEndPoint(remote.Address, remote.Port);
                        if (type != VoicePacketType.Audio || length == 0 || length % 2 != 0) continue;
                        streamId = sender.StreamId;
                        targets = endpoints
                            .Where(p => p.Key != token && p.Value.CallId == sender.CallId &&
                                        p.Value.Address != null)
                            .Select(p => p.Value.Address!).ToArray();
                    }

                    // Không chuyển token bí mật của người gửi tới các thành viên khác.
                    streamId.TryWriteBytes(packet.AsSpan(1, 16));
                    foreach (IPEndPoint target in targets)
                    {
                        try { udp.Send(packet, VoicePacket.HeaderSize + length, target); }
                        catch (SocketException) { }
                    }
                }
                catch (SocketException) { if (stopped) break; }
                catch (ObjectDisposedException) { break; }
            }
        }

        public void Dispose()
        {
            stopped = true;
            udp.Close();
            udp.Dispose();
            lock (gate) endpoints.Clear();
        }
    }
}
