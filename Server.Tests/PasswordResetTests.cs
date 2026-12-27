using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

public class PasswordResetTests
{
    private const string Account = "account:1:test@example.com";

    [Fact]
    public void ValidCodeCreatesSingleUseToken()
    {
        var service = new global::Server.PasswordResetService();
        string code = "";
        Assert.Equal("OK|OTP_SENT", service.RequestCode(Account, c => code = c));
        Assert.Matches("^[0-9]{6}$", code);
        string response = service.VerifyCode(Account, code);
        Assert.StartsWith("OK|OTP_VERIFIED|", response);
        string token = response.Split('|')[2];
        Assert.Equal(64, token.Length);
        Assert.Equal("ERR|OTP_INVALID", service.VerifyCode(Account, code));
        Assert.False(service.TryConsumeToken("account:2:other@example.com", token));
        Assert.True(service.TryConsumeToken(Account, token));
        Assert.False(service.TryConsumeToken(Account, token));
    }

    [Fact]
    public void FiveWrongAttemptsInvalidateCode()
    {
        var service = new global::Server.PasswordResetService();
        string code = "";
        service.RequestCode(Account, c => code = c);
        string wrong = code == "000000" ? "111111" : "000000";
        for (int i = 0; i < 5; i++)
            Assert.Equal("ERR|OTP_INVALID", service.VerifyCode(Account, wrong));
        Assert.Equal("ERR|OTP_INVALID", service.VerifyCode(Account, code));
    }

    [Fact]
    public void OtpExpiresAfterFiveMinutes()
    {
        DateTimeOffset clock = DateTimeOffset.UtcNow;
        var service = new global::Server.PasswordResetService(() => clock);
        string code = "";
        service.RequestCode(Account, c => code = c);
        clock = clock.AddMinutes(5);
        Assert.Equal("ERR|OTP_INVALID", service.VerifyCode(Account, code));
    }

    [Fact]
    public void ResetTokenExpiresAfterFiveMinutes()
    {
        DateTimeOffset clock = DateTimeOffset.UtcNow;
        var service = new global::Server.PasswordResetService(() => clock);
        string code = "";
        service.RequestCode(Account, c => code = c);
        string token = service.VerifyCode(Account, code).Split('|')[2];
        clock = clock.AddMinutes(5);
        Assert.False(service.TryConsumeToken(Account, token));
    }

    [Fact]
    public void ResendHasCooldownAndRevokesOldToken()
    {
        DateTimeOffset clock = DateTimeOffset.UtcNow;
        var service = new global::Server.PasswordResetService(() => clock);
        string code = "";
        service.RequestCode(Account, c => code = c);
        string token = service.VerifyCode(Account, code).Split('|')[2];
        Assert.Equal("ERR|RATE_LIMIT", service.RequestCode(Account, _ => { }));
        clock = clock.AddSeconds(60);
        Assert.Equal("OK|OTP_SENT", service.RequestCode(Account, _ => { }));
        Assert.False(service.TryConsumeToken(Account, token));
    }

    [Fact]
    public void RequestsAreLimitedPerHour()
    {
        DateTimeOffset clock = DateTimeOffset.UtcNow;
        var service = new global::Server.PasswordResetService(() => clock);
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal("OK|OTP_SENT", service.RequestCode(Account, _ => { }));
            clock = clock.AddSeconds(61);
        }
        Assert.Equal("ERR|RATE_LIMIT", service.RequestCode(Account, _ => { }));
        clock = clock.AddHours(1);
        Assert.Equal("OK|OTP_SENT", service.RequestCode(Account, _ => { }));
    }

    [Fact]
    public void UnknownEmailHasGenericResponseWithoutValidOtp()
    {
        var service = new global::Server.PasswordResetService();
        Assert.Equal("OK|OTP_SENT", service.RequestCode("unknown:test@example.com", null));
        Assert.Equal("ERR|OTP_INVALID", service.VerifyCode("unknown:test@example.com", "123456"));
    }

    [Fact]
    public void FailedDeliveryDoesNotActivateCode()
    {
        var service = new global::Server.PasswordResetService();
        string code = "";
        Assert.Throws<InvalidOperationException>(() =>
            service.RequestCode(Account, c => { code = c; throw new InvalidOperationException(); }));
        Assert.Equal("ERR|OTP_INVALID", service.VerifyCode(Account, code));
    }

    [Fact]
    public void ConcurrentConfirmationsConsumeTokenOnlyOnce()
    {
        var service = new global::Server.PasswordResetService();
        string code = "";
        service.RequestCode(Account, c => code = c);
        string token = service.VerifyCode(Account, code).Split('|')[2];
        var results = new bool[12];
        Parallel.For(0, results.Length, i => results[i] = service.TryConsumeToken(Account, token));
        Assert.Equal(1, results.Count(r => r));
    }
}
