using ChatProtocol;
using NAudio.Wave;
using System;
using System.Net.Sockets;
using System.Threading;

namespace SampleChatApp
{
    public sealed class VoiceAudioEngine : IDisposable
    {
        private const int SioUdpConnReset = unchecked((int)0x9800000C);

        private readonly object _sendLock = new();
        private readonly Guid _token;
        private readonly VoiceCodec _codec;
        private readonly UdpClient _udp;
        private readonly WaveIn _mic;
        private readonly WaveOut _speaker;
        private readonly BufferedWaveProvider _playbackBuffer;
        private readonly Thread _receiveThread;
        private readonly System.Threading.Timer _keepAliveTimer;

        private uint _sequence;
        private volatile bool _disposed;
        public volatile bool IsMicMuted;
        public volatile bool IsSpeakerMuted;

        public VoiceAudioEngine(string host, int udpPort, Guid token, VoiceCodec codec)
        {
            if (WaveIn.DeviceCount == 0)
                throw new InvalidOperationException("Không tìm thấy microphone.");

            _token = token;
            _codec = codec;

            _udp = new UdpClient();
            try
            {
                try { _udp.Client.IOControl(SioUdpConnReset, new byte[] { 0 }, null); } catch { }
                _udp.Connect(host, udpPort);

                var format = new WaveFormat(
                    VoiceProtocol.SampleRate,
                    VoiceProtocol.BitsPerSample,
                    VoiceProtocol.Channels);

                _playbackBuffer = new BufferedWaveProvider(format, TimeSpan.FromMilliseconds(300))
                {
                    DiscardOnBufferOverflow = true
                };

                _speaker = new WaveOut { BufferMilliseconds = 80, NumberOfBuffers = 2 };
                _speaker.Init(_playbackBuffer);

                _mic = new WaveIn
                {
                    WaveFormat = format,
                    BufferMilliseconds = VoiceProtocol.FrameMilliseconds
                };
                _mic.DataAvailable += OnMicDataAvailable;

                _receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "VoiceUdpReceive" };
                _keepAliveTimer = new System.Threading.Timer(
                    _ => SendPacket(VoicePacketType.KeepAlive, ReadOnlySpan<byte>.Empty),
                    null,
                    TimeSpan.Zero,
                    TimeSpan.FromSeconds(2));
            }
            catch
            {
                try { _mic?.Dispose(); } catch { }
                try { _speaker?.Dispose(); } catch { }
                try { _udp.Close(); _udp.Dispose(); } catch { }
                throw;
            }
        }

        public void Start()
        {
            _speaker.Play();
            _mic.StartRecording();
            _receiveThread.Start();
        }

        private void OnMicDataAvailable(object? sender, WaveInEventArgs e)
        {
            if (_disposed || IsMicMuted || e.BytesRecorded <= 0) return;

            for (int offset = 0; offset < e.BytesRecorded; offset += VoiceProtocol.MaxPayloadBytes)
            {
                int count = Math.Min(VoiceProtocol.MaxPayloadBytes, e.BytesRecorded - offset);
                SendPacket(VoicePacketType.Audio, e.Buffer.AsSpan(offset, count));
            }
        }

        private void SendPacket(VoicePacketType type, ReadOnlySpan<byte> payload)
        {
            if (_disposed) return;
            try
            {
                uint seq = Interlocked.Increment(ref _sequence);
                byte[] packet = VoicePacket.Build(type, _token, seq, _codec, payload);
                lock (_sendLock) _udp.Send(packet, packet.Length);
            }
            catch { /* bỏ qua lỗi gửi tạm thời */ }
        }

        private void ReceiveLoop()
        {
            System.Net.IPEndPoint remote = new(System.Net.IPAddress.Any, 0);
            while (!_disposed)
            {
                try
                {
                    byte[] data = _udp.Receive(ref remote);
                    if (IsSpeakerMuted) continue;
                    if (!VoicePacket.TryParseHeader(
                        data, out var type, out _, out _, out _, out int payloadLen))
                        continue;

                    if (type == VoicePacketType.Audio && payloadLen > 0 && payloadLen % 2 == 0)
                        _playbackBuffer.AddSamples(data, VoicePacket.HeaderSize, payloadLen);
                }
                catch (SocketException) { if (_disposed) break; }
                catch (ObjectDisposedException) { break; }
                catch { /* bỏ qua gói lỗi */ }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _keepAliveTimer.Dispose(); } catch { }
            try { _mic.DataAvailable -= OnMicDataAvailable; _mic.StopRecording(); _mic.Dispose(); } catch { }
            try { _speaker.Stop(); _speaker.Dispose(); } catch { }
            try { _udp.Close(); _udp.Dispose(); } catch { }
        }
    }
}