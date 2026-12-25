using System.Buffers.Binary;

namespace ChatProtocol
{
    // Dùng chung cho Server và SampleChatApp (client link file này).
    // Mỗi khung hình chia sẻ màn hình = [int32 little-endian: độ dài][ảnh JPEG].
    internal static class ScreenFraming
    {
        public const int MaxFrameBytes = 4 * 1024 * 1024;

        public static void WriteFrame(Stream s, ReadOnlySpan<byte> data)
        {
            Span<byte> header = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
            s.Write(header);
            s.Write(data);
            s.Flush();
        }

        // null = bên kia đóng kết nối đúng lúc giữa hai khung hình.
        public static byte[]? ReadFrame(Stream s)
        {
            byte[] header = new byte[4];
            int first = s.Read(header, 0, 4);
            if (first == 0) return null;
            s.ReadExactly(header, first, 4 - first);

            int length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (length <= 0 || length > MaxFrameBytes)
                throw new InvalidDataException("Khung hình không hợp lệ.");

            byte[] data = new byte[length];
            s.ReadExactly(data);
            return data;
        }
    }
}
