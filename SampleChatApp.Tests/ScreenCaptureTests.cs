using SampleChatApp;
using Xunit;

[Trait("Category", "Unit")]
public class ScreenCaptureTests
{
    [Fact]
    public void CaptureJpeg_ReturnsJpegAtMost1280Wide()
    {
        byte[] jpeg = ScreenSharer.CaptureJpeg();

        Assert.True(jpeg.Length > 2 && jpeg[0] == 0xFF && jpeg[1] == 0xD8, "không phải JPEG");
        using var image = System.Drawing.Image.FromStream(new MemoryStream(jpeg));
        Assert.InRange(image.Width, 1, 1280);
    }
}
