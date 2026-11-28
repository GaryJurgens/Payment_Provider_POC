using System.Text;
using Zapper_Technical_Test.Payments.Application.Security;

namespace Payments.Tests;

public class CallbackAuthenticatorTests
{
    [Fact]
    public void IsValidSwitchSignature_MatchesPdfWorkedExample()
    {
        const string secret = "k7Qf2mZr9XpL4vNcA8sTgH3wYbE6dJ5u";
        const string body = "{\"transactionUUID\":\"7f3a9c12-4b8e-4d21-9f0a-6c5e2d81b4a7\",\"transactionType\":\"Reversal\",\"transactionDateTime\":\"2026-03-04T08:02:11.417\",\"rrn\":\"MR43851259\",\"transactionAmount\":1999,\"currencyCode\":\"ZAR\",\"txResultCode\":\"00\",\"isApproved\":true}";
        const string expectedSignature = "KURAJlPrV3BWvWzsGBgr0EzClUSfu3itG62dM5Lqy/Y=";

        var result = CallbackAuthenticator.IsValidSwitchSignature(
            Encoding.UTF8.GetBytes(body),
            expectedSignature,
            secret);

        Assert.True(result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-base64!!!")]
    [InlineData("KURAJlPrV3BWvWzsGBgr0EzClUSfu3itG62dM5Lqy/Z=")]
    public void IsValidSwitchSignature_RejectsInvalidOrMissingSignature(string? signature)
    {
        var body = Encoding.UTF8.GetBytes("{\"test\":true}");
        Assert.False(CallbackAuthenticator.IsValidSwitchSignature(body, signature, "secret"));
    }

    [Fact]
    public void IsValidBasicAuth_AcceptsValidCredentials()
    {
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes("acme-user:acme-pass"));
        Assert.True(CallbackAuthenticator.IsValidBasicAuth($"Basic {token}", "acme-user", "acme-pass"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer some-token")]
    [InlineData("Basic not-base64!!!")]
    public void IsValidBasicAuth_RejectsInvalidHeaders(string? header)
    {
        Assert.False(CallbackAuthenticator.IsValidBasicAuth(header, "acme-user", "acme-pass"));
    }

    [Fact]
    public void IsValidBasicAuth_RejectsWrongPassword()
    {
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes("acme-user:wrong"));
        Assert.False(CallbackAuthenticator.IsValidBasicAuth($"Basic {token}", "acme-user", "acme-pass"));
    }
}
