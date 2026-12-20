using SampleChatApp.Ui;
using Xunit;

[Trait("Category", "Unit")]
public class ChatFormatTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Local);
    private static DateTime Utc(int y, int mo, int d, int h, int mi, int s = 0) =>
        new DateTime(y, mo, d, h, mi, s, DateTimeKind.Local).ToUniversalTime();

    [Fact]
    public void ParsePush_Msg_KeepsPipesInText()
    {
        var p = ChatFormat.ParsePush("MSG|5|a@x|2026-12-20T07:00:00.0000000Z|a|b");
        Assert.NotNull(p);
        Assert.Equal(5, p!.ConversationId);
        Assert.Equal("a@x", p.SenderEmail);
        Assert.Equal("a|b", p.Text);
        Assert.Null(p.FileId);
        Assert.Equal(DateTimeKind.Utc, p.SentAtUtc.Kind);
        Assert.Equal(new DateTime(2026, 12, 20, 7, 0, 0, DateTimeKind.Utc), p.SentAtUtc);
    }

    [Fact]
    public void ParsePush_File()
    {
        var p = ChatFormat.ParsePush("FILE|7|b@x|2026-12-20T07:00:00.0000000Z|abc123|2048|bao cao.pdf");
        Assert.NotNull(p);
        Assert.Equal(7, p!.ConversationId);
        Assert.Equal("abc123", p.FileId);
        Assert.Equal(2048, p.FileSize);
        Assert.Equal("bao cao.pdf", p.Text);
    }

    [Theory]
    [InlineData("MSG|x")]
    [InlineData("OK|JOIN")]
    [InlineData("MSG|x|a@x|2026-12-20T07:00:00Z|hi")]
    [InlineData("FILE|7|b@x|2026-12-20T07:00:00Z|abc|notnum|n.pdf")]
    public void ParsePush_Garbage_ReturnsNull(string line) => Assert.Null(ChatFormat.ParsePush(line));

    [Fact]
    public void ListTime_TodayYesterdayOlder()
    {
        Assert.Equal("08:05", ChatFormat.ListTime(Utc(2026, 12, 20, 8, 5), Now));
        Assert.Equal("Hôm qua", ChatFormat.ListTime(Utc(2026, 12, 19, 23, 59), Now));
        Assert.Equal("01/12", ChatFormat.ListTime(Utc(2026, 12, 1, 9, 0), Now));
    }

    [Fact]
    public void DayDivider_TodayYesterdayOlder()
    {
        Assert.Equal("Hôm nay", ChatFormat.DayDivider(Utc(2026, 12, 20, 0, 1), Now));
        Assert.Equal("Hôm qua", ChatFormat.DayDivider(Utc(2026, 12, 19, 12, 0), Now));
        Assert.Equal("01/12/2026", ChatFormat.DayDivider(Utc(2026, 12, 1, 9, 0), Now));
    }

    [Fact]
    public void Preview_Cases()
    {
        Assert.Equal("Chưa có tin nhắn", ChatFormat.Preview(null, false, null, "me@x"));
        Assert.Equal("Bạn: hi", ChatFormat.Preview("hi", false, "ME@x", "me@x"));
        Assert.Equal("🖼 a.png", ChatFormat.Preview("a.png", true, "you@x", "me@x"));
        Assert.Equal("Bạn: 📎 b.pdf", ChatFormat.Preview("b.pdf", true, "me@x", "me@x"));
        Assert.Equal("dòng 1 dòng 2", ChatFormat.Preview("dòng 1\r\ndòng 2", false, "you@x", "me@x"));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(7, "7")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    public void Badge_Cases(int n, string expected) => Assert.Equal(expected, ChatFormat.Badge(n));

    [Fact]
    public void StartsNewGroup_Cases()
    {
        var t = Utc(2026, 12, 20, 9, 0);
        Assert.True(ChatFormat.StartsNewGroup(null, null, "a@x", t));
        Assert.False(ChatFormat.StartsNewGroup("a@x", t, "A@x", t.AddMinutes(4).AddSeconds(59)));
        Assert.True(ChatFormat.StartsNewGroup("a@x", t, "a@x", t.AddMinutes(5).AddSeconds(1)));
        Assert.True(ChatFormat.StartsNewGroup("a@x", t, "b@x", t.AddSeconds(1)));
        var beforeMidnight = Utc(2026, 12, 19, 23, 59);
        Assert.True(ChatFormat.StartsNewGroup("a@x", beforeMidnight, "a@x", beforeMidnight.AddMinutes(2)));
    }

    [Theory]
    [InlineData("a.PDF", FileKind.Pdf)]
    [InlineData("b.docx", FileKind.Word)]
    [InlineData("c.doc", FileKind.Other)]
    [InlineData("d.jpeg", FileKind.Image)]
    [InlineData("e.zip", FileKind.Other)]
    public void Kind_Cases(string name, FileKind kind) => Assert.Equal(kind, ChatFormat.Kind(name));

    [Fact]
    public void CanPreview_OnlyImagePdfDocx()
    {
        Assert.True(ChatFormat.CanPreview("x.docx"));
        Assert.False(ChatFormat.CanPreview("x.xlsx"));
    }

    [Fact]
    public void Size_Formats()
    {
        Assert.Equal("512 B", ChatFormat.Size(512));
        Assert.Equal("409.5 KB", ChatFormat.Size(419_328));
        Assert.Equal("2 MB", ChatFormat.Size(2 * 1024 * 1024));
    }
}
