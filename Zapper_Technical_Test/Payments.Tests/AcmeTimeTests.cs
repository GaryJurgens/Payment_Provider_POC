using Zapper_Technical_Test.Payments.Application.Services;

namespace Payments.Tests;

public class AcmeTimeTests
{
    [Fact]
    public void ToSast_ConvertsUtcToUnspecifiedPlusTwoTruncatedToMs()
    {
        var utc = new DateTime(2026, 3, 1, 11, 56, 36, 533, DateTimeKind.Utc).AddTicks(1234);
        var sast = AcmeTime.ToSast(utc);

        Assert.Equal(DateTimeKind.Unspecified, sast.Kind);
        Assert.Equal(new DateTime(2026, 3, 1, 13, 56, 36, 533, DateTimeKind.Unspecified), sast);
    }

    [Fact]
    public void ToUtc_TreatsUnspecifiedAsSast()
    {
        var sast = new DateTime(2026, 3, 1, 13, 56, 36, 533, DateTimeKind.Unspecified);
        var utc = AcmeTime.ToUtc(sast);

        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        Assert.Equal(new DateTime(2026, 3, 1, 11, 56, 36, 533, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void ToUtc_PreservesUtc()
    {
        var utc = new DateTime(2026, 3, 1, 11, 56, 36, 533, DateTimeKind.Utc);
        Assert.Equal(utc, AcmeTime.ToUtc(utc));
    }
}
