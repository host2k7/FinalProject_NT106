using SampleChatApp;
using Xunit;

// Cần server đang chạy (CHATAPP_HOST hoặc 127.0.0.1:9999). Chạy riêng: dotnet test SampleChatApp.Tests --filter Category=Server
[Trait("Category", "Server")]
public class ClientFileRoundTripTests
{
    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private static RegistrationPayload NewUser(string id, string suffix)
    {
        var u = new RegistrationPayload
        {
            FullName = "Test " + suffix,
            Email = $"u{suffix}{id}@test.local",
            Password = "Pass123!",
            Username = $"u{suffix}{id}",
            Nametag = $"{id}{suffix}"
        };
        Assert.Equal("OK|REGISTERED", ServerApi.Send("REGISTER", u));
        return u;
    }

    [Fact]
    public void UploadThenDownload_ReturnsSameBytesAndReportsProgress()
    {
        string id = Guid.NewGuid().ToString("N")[..8];
        var a = NewUser(id, "a");
        var b = NewUser(id, "b");
        Assert.Equal("OK|REQUEST_SENT", ServerApi.Send("FRIEND_SEND", new { a.Email, a.Password, b.Username, b.Nametag }));
        Assert.Equal("OK|ACCEPTED", ServerApi.Send("FRIEND_ACCEPT", new { b.Email, b.Password, RequesterEmail = a.Email }));
        string conv = ServerApi.Send("GETCONV", new { a.Email, a.Password, OtherEmail = b.Email });
        int convId = int.Parse(conv[5..]);

        byte[] data = new byte[300_000];
        new Random(1).NextBytes(data);
        string path = Path.Combine(Path.GetTempPath(), $"anh {id}.png");
        File.WriteAllBytes(path, data);

        long last = 0;
        string response = ServerApi.UploadFile(a, convId, path, new SyncProgress(n => last = n));
        File.Delete(path);

        Assert.StartsWith("OK|FILE|", response);
        Assert.Equal(300_000, last);

        var ms = new MemoryStream();
        Assert.Equal(300_000, ServerApi.DownloadFile(b, response[8..], ms));
        Assert.Equal(data, ms.ToArray());
    }

    [Fact]
    public void DownloadFile_UnknownId_ThrowsWithServerError()
    {
        var a = NewUser(Guid.NewGuid().ToString("N")[..8], "x");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ServerApi.DownloadFile(a, "khongtontai", new MemoryStream()));
        Assert.Contains("NOT_FOUND", ex.Message);
    }
}
