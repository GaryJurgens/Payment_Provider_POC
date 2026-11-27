using System.Text;
using Zapper_Technical_Test.Payments.Application.Security;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Payments.Tests;

public class CallbackAndAcceptorNameTests
{
    // Worked example from Appendix A.
    private const string Secret = "k7Qf2mZr9XpL4vNcA8sTgH3wYbE6dJ5u";
    private const string Body =
        "{\"transactionUUID\":\"7f3a9c12-4b8e-4d21-9f0a-6c5e2d81b4a7\",\"transactionType\":\"Reversal\"," +
        "\"transactionDateTime\":\"2026-03-04T08:02:11.417\",\"rrn\":\"MR43851259\",\"transactionAmount\":1999," +
        "\"currencyCode\":\"ZAR\",\"txResultCode\":\"00\",\"isApproved\":true}";
    private const string Signature = "KURAJlPrV3BWvWzsGBgr0EzClUSfu3itG62dM5Lqy/Y=";

    [Fact]
    public void Switch_signature_from_the_spec_example_is_valid() =>
        Assert.True(CallbackAuthenticator.IsValidSwitchSignature(Encoding.UTF8.GetBytes(Body), Signature, Secret));

    [Fact]
    public void Tampered_body_is_rejected() =>
        Assert.False(CallbackAuthenticator.IsValidSwitchSignature(
            Encoding.UTF8.GetBytes(Body.Replace("1999", "9999")), Signature, Secret));

    [Fact]
    public void Missing_signature_or_secret_is_rejected()
    {
        Assert.False(CallbackAuthenticator.IsValidSwitchSignature(Encoding.UTF8.GetBytes(Body), null, Secret));
        Assert.False(CallbackAuthenticator.IsValidSwitchSignature(Encoding.UTF8.GetBytes(Body), Signature, ""));
    }

    [Fact]
    public void Basic_auth_accepts_only_the_configured_credentials()
    {
        var good = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("acme:pass"));
        var bad = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("acme:wrong"));
        Assert.True(CallbackAuthenticator.IsValidBasicAuth(good, "acme", "pass"));
        Assert.False(CallbackAuthenticator.IsValidBasicAuth(bad, "acme", "pass"));
        Assert.False(CallbackAuthenticator.IsValidBasicAuth(null, "acme", "pass"));
        Assert.False(CallbackAuthenticator.IsValidBasicAuth(good, "", ""));
    }

    [Fact]
    public void Card_acceptor_name_is_40_chars_with_positional_fields()
    {
        var name = PaymentService.BuildCardAcceptorName(new SubMerchant
        {
            TradingName = "Cafe del Sol",
            City = "Cape Town",
            Region = "WC",
            Country = "ZA"
        });

        Assert.Equal(40, name.Length);
        Assert.Equal('*', name[3]);                       // asterisk at position 4
        Assert.Equal("ZAP*CAFE DEL SOL", name[..16]);
        Assert.Equal("CAPE TOWN", name.Substring(23, 13).TrimEnd());
        Assert.Equal("WC", name.Substring(36, 2));
        Assert.Equal("ZA", name.Substring(38, 2));
    }

    [Fact]
    public void Long_values_are_truncated_to_their_fields()
    {
        var name = PaymentService.BuildCardAcceptorName(new SubMerchant
        {
            TradingName = "An Extremely Long Trading Name Ltd",
            City = "Port Elizabeth Central",
            Region = "EC",
            Country = "ZA"
        });

        Assert.Equal(40, name.Length);
        Assert.EndsWith("ECZA", name);
    }
}
