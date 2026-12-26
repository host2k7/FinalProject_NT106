using Xunit;

public class ScreenShareHistoryTests
{
    [Theory]
    [InlineData(0.4, "Đã chia sẻ màn hình (dưới 1 giây).")]
    [InlineData(42, "Đã chia sẻ màn hình (42 giây).")]
    [InlineData(60, "Đã chia sẻ màn hình (1 phút).")]
    [InlineData(192, "Đã chia sẻ màn hình (3 phút 12 giây).")]
    [InlineData(3600 + 125, "Đã chia sẻ màn hình (1 giờ 2 phút 5 giây).")]
    public void Summary_FormatsDuration(double seconds, string expected)
    {
        Assert.Equal(expected, Server.Server.ScreenShareSummary(TimeSpan.FromSeconds(seconds)));
    }
}
