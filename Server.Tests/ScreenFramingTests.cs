using ChatProtocol;
using Xunit;

public class ScreenFramingTests
{
    [Fact]
    public void WriteThenRead_ReturnsSameFramesInOrder()
    {
        var s = new MemoryStream();
        ScreenFraming.WriteFrame(s, new byte[] { 1, 2, 3 });
        ScreenFraming.WriteFrame(s, new byte[] { 9 });
        s.Position = 0;
        Assert.Equal(new byte[] { 1, 2, 3 }, ScreenFraming.ReadFrame(s));
        Assert.Equal(new byte[] { 9 }, ScreenFraming.ReadFrame(s));
        Assert.Null(ScreenFraming.ReadFrame(s));
    }

    [Fact]
    public void ReadFrame_LengthOverMax_Throws()
    {
        var s = new MemoryStream(BitConverter.GetBytes(ScreenFraming.MaxFrameBytes + 1));
        Assert.Throws<InvalidDataException>(() => ScreenFraming.ReadFrame(s));
    }

    [Fact]
    public void ReadFrame_ZeroLength_Throws()
    {
        var s = new MemoryStream(BitConverter.GetBytes(0));
        Assert.Throws<InvalidDataException>(() => ScreenFraming.ReadFrame(s));
    }

    [Fact]
    public void ReadFrame_Truncated_Throws()
    {
        var s = new MemoryStream();
        s.Write(BitConverter.GetBytes(10));
        s.Write(new byte[] { 1, 2, 3 });
        s.Position = 0;
        Assert.Throws<EndOfStreamException>(() => ScreenFraming.ReadFrame(s));
    }
}
