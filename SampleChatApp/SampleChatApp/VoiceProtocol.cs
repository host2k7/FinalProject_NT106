using System;
using System.Buffers.Binary;

namespace ChatProtocol
{
    public enum VoiceCodec : byte
    {
        Pcm16kMono = 1,
        // Sau này nâng cấp thêm: Opus = 2
    }

    public enum VoicePacketType : byte
    {
        KeepAlive = 1,
        Audio = 2
    }

    public static class VoiceProtocol
    {
        public const int DefaultUdpPort = 10000;
        public const int SampleRate = 16000;
        public const int Channels = 1;
        public const int BitsPerSample = 16;
        public const int FrameMilliseconds = 20;
        public const int MaxPayloadBytes = 1024; // an toàn dưới MTU

        // Client -> Server (TCP)
        public const string CmdInvite = "CALL_INVITE";
        public const string CmdAccept = "CALL_ACCEPT";
        public const string CmdReject = "CALL_REJECT";
        public const string CmdCancel = "CALL_CANCEL";
        public const string CmdEnd = "CALL_END";

        // Server -> Client (TCP)
        public const string EvtOutgoing = "CALL_OUTGOING";   // CALL_OUTGOING|<callId>|<calleeEmail>
        public const string EvtIncoming = "CALL_INCOMING";   // CALL_INCOMING|<callId>|<callerEmail>
        public const string EvtAccepted = "CALL_ACCEPTED";   // CALL_ACCEPTED|<callId>|<peerEmail>|<udpPort>|<token>|<codecId>
        public const string EvtEnded = "CALL_ENDED";         // CALL_ENDED|<callId>|<reason>
        public const string EvtFailed = "CALL_FAILED";       // CALL_FAILED|<reason>
        public const string EvtHandled = "CALL_HANDLED";     // CALL_HANDLED|<callId> (đã xử lý ở cửa sổ khác)

        public static string ReasonText(string reason) => reason switch
        {
            "REJECTED" => "Người dùng đã từ chối cuộc gọi.",
            "CANCELLED" => "Cuộc gọi đã bị hủy.",
            "ENDED" => "Cuộc gọi đã kết thúc.",
            "BUSY" => "Người dùng đang trong cuộc gọi khác.",
            "OFFLINE" => "Người dùng hiện không trực tuyến.",
            "TIMEOUT" => "Không có phản hồi.",
            "CALL_NOT_ACTIVE" => "Cuộc gọi nhóm đã kết thúc.",
            "DISCONNECTED" => "Mất kết nối trong cuộc gọi.",
            "NOT_FRIENDS" => "Chỉ có thể gọi cho bạn bè đã chấp nhận.",
            "ALREADY_IN_CALL" => "Bạn đang trong một cuộc gọi khác.",
            "INVALID" => "Yêu cầu cuộc gọi không hợp lệ.",
            _ => "Cuộc gọi kết thúc."
        };
    }

    // Header cố định 24 byte (little-endian):
    // [0]      byte   PacketType
    // [1..17]  16B    Token (Guid)
    // [17..21] uint32 Sequence
    // [21]     byte   CodecId
    // [22..24] ushort PayloadLength
    public static class VoicePacket
    {
        public const int HeaderSize = 24;

        public static byte[] Build(
            VoicePacketType type,
            Guid token,
            uint sequence,
            VoiceCodec codec,
            ReadOnlySpan<byte> payload)
        {
            if (payload.Length > VoiceProtocol.MaxPayloadBytes)
                throw new ArgumentOutOfRangeException(nameof(payload));

            byte[] packet = new byte[HeaderSize + payload.Length];
            packet[0] = (byte)type;
            token.TryWriteBytes(packet.AsSpan(1, 16));
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(17, 4), sequence);
            packet[21] = (byte)codec;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(22, 2), (ushort)payload.Length);
            payload.CopyTo(packet.AsSpan(HeaderSize));
            return packet;
        }

        public static bool TryParseHeader(
            ReadOnlySpan<byte> packet,
            out VoicePacketType type,
            out Guid token,
            out uint sequence,
            out VoiceCodec codec,
            out int payloadLength)
        {
            type = default;
            token = Guid.Empty;
            sequence = 0;
            codec = default;
            payloadLength = 0;

            if (packet.Length < HeaderSize) return false;

            type = (VoicePacketType)packet[0];
            if (type is not (VoicePacketType.KeepAlive or VoicePacketType.Audio)) return false;

            token = new Guid(packet.Slice(1, 16));
            sequence = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(17, 4));
            codec = (VoiceCodec)packet[21];
            payloadLength = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(22, 2));

            if (payloadLength > VoiceProtocol.MaxPayloadBytes) return false;
            return packet.Length >= HeaderSize + payloadLength;
        }

        // Xóa token người gửi trước khi relay để bên nhận không giả mạo endpoint.
        public static void ClearToken(Span<byte> packet)
        {
            if (packet.Length >= HeaderSize)
                packet.Slice(1, 16).Clear();
        }
    }
}
