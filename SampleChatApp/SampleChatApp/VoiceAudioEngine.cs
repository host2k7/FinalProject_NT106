using ChatProtocol;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Collections.Generic;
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
        private readonly MixingSampleProvider _mixer;
        private readonly Dictionary<Guid, (BufferedWaveProvider Buffer, ISampleProvider Source, DateTime Last)> _streams = new();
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

                _mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(
                    VoiceProtocol.SampleRate, VoiceProtocol.Channels)) { ReadFully = true };

                _speaker = new WaveOut { BufferMilliseconds = 80, NumberOfBuffers = 2 };
                _speaker.Init(_mixer.ToWaveProvider());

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
                        data, out var type, out Guid streamId, out _, out var codec, out int payloadLen))
                        continue;

                    if (type == VoicePacketType.Audio && streamId != Guid.Empty &&
                        codec == _codec && payloadLen > 0 && payloadLen % 2 == 0)
                        AddPlaybackSamples(streamId, data, payloadLen);
                }
                catch (SocketException) { if (_disposed) break; }
                catch (ObjectDisposedException) { break; }
                catch { /* bỏ qua gói lỗi */ }
            }
        }

        private void AddPlaybackSamples(Guid streamId, byte[] data, int length)
        {
            // Mỗi người có bộ đệm riêng để các giọng nói được trộn cùng lúc.
            DateTime now = DateTime.UtcNow;
            foreach (Guid old in new List<Guid>(_streams.Keys))
            {
                if (now - _streams[old].Last <= TimeSpan.FromSeconds(15)) continue;
                _mixer.RemoveMixerInput(_streams[old].Source);
                _streams.Remove(old);
            }
            if (!_streams.TryGetValue(streamId, out var stream))
            {
                if (_streams.Count >= 50) return;
                var format = new WaveFormat(VoiceProtocol.SampleRate, VoiceProtocol.BitsPerSample, VoiceProtocol.Channels);
                var buffer = new BufferedWaveProvider(format, TimeSpan.FromMilliseconds(300)) { DiscardOnBufferOverflow = true };
                var source = buffer.ToSampleProvider();
                _mixer.AddMixerInput(source);
                stream = (buffer, source, now);
            }
            stream.Buffer.AddSamples(data, VoicePacket.HeaderSize, length);
            _streams[streamId] = (stream.Buffer, stream.Source, now);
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
