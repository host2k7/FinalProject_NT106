using System.Text;
using ChatProtocol;
using Xunit;

public class FileFramingTests
{
    [Fact]
    public void ReadHeaderLine_StopsAtNewline_LeavesRestUnread()
    {
        var s = new MemoryStream(Encoding.UTF8.GetBytes("FILE_UP|abc\r\nXYZ"));
        Assert.Equal("FILE_UP|abc", FileFraming.ReadHeaderLine(s));
        Assert.Equal('X', s.ReadByte());
    }

    [Fact]
    public void ReadHeaderLine_EmptyStream_ReturnsNull()
    {
        Assert.Null(FileFraming.ReadHeaderLine(new MemoryStream()));
    }

    [Fact]
    public void ReadHeaderLine_TooLong_Throws()
    {
        var s = new MemoryStream(Enumerable.Repeat((byte)'a', 70_000).ToArray());
        Assert.Throws<InvalidDataException>(() => FileFraming.ReadHeaderLine(s));
    }

    [Fact]
    public void CopyExactly_CopiesCountAndReportsProgress()
    {
        var src = new MemoryStream(new byte[200_000]);
        var dst = new MemoryStream();
        long last = 0;
        FileFraming.CopyExactly(src, dst, 150_000, n => last = n);
        Assert.Equal(150_000, dst.Length);
        Assert.Equal(150_000, last);
    }

    [Fact]
    public void CopyExactly_ShortSource_Throws()
    {
        Assert.Throws<EndOfStreamException>(() =>
            FileFraming.CopyExactly(new MemoryStream(new byte[10]), new MemoryStream(), 20));
    }

    [Fact]
    public void IsImage_ByExtension()
    {
        Assert.True(FileFraming.IsImage("a.PNG"));
        Assert.False(FileFraming.IsImage("a.pdf"));
    }
}
