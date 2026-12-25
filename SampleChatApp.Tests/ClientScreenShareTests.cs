using ChatProtocol;
using SampleChatApp;
using Xunit;

// Cần server đang chạy và đã chạy docs\seed-demo.ps1 (alice/bob đã là bạn).
// Chạy riêng: dotnet test SampleChatApp.Tests --filter Category=Server
[Trait("Category", "Server")]
public class ClientScreenShareTests
{
    private static CredentialsPayload User(string name) => new() { Email = $"{name}@demo.local", Password = "Demo123!" };

    [Fact]
    public void ShareRealScreen_ViewerReceivesDecodableFrames_ThenSeesEndWhenStopped()
    {
        var alice = User("alice");
        var bob = User("bob");
        int convId = int.Parse(ServerApi.Send("GETCONV", new { alice.Email, alice.Password, OtherEmail = bob.Email })[5..]);

        var shareConn = ScreenConnection.Open(alice, convId, "share");
        Assert.Equal("OK", shareConn.Response);
        bool stoppedRaised = false;
        var sharer = new ScreenSharer(shareConn, convId);
        sharer.Stopped += () => stoppedRaised = true;

        using var view = ScreenConnection.Open(bob, convId, "view");
        Assert.Equal("OK|alice@demo.local", view.Response);
        view.Stream.ReadTimeout = 5000;

        for (int i = 0; i < 2; i++)
        {
            byte[] frame = ScreenFraming.ReadFrame(view.Stream)!;
            using var image = System.Drawing.Image.FromStream(new MemoryStream(frame));
            Assert.InRange(image.Width, 1, 1280);
        }

        sharer.Dispose();
        // Server đóng kết nối xem khi người chia sẻ dừng (có thể còn vài khung đang trên đường).
        byte[]? last;
        int guard = 0;
        do last = ScreenFraming.ReadFrame(view.Stream); while (last != null && ++guard < 20);
        Assert.Null(last);
        Thread.Sleep(300);
        Assert.True(stoppedRaised);

        using var again = ScreenConnection.Open(bob, convId, "share");
        Assert.Equal("OK", again.Response);
    }
}
