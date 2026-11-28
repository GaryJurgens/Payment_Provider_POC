using Zapper_Technical_Test.Payments.Infrastructure.Domain;

namespace Payments.Tests;

public class PaymentRulesTests
{
    [Theory]
    [InlineData(PaymentStatus.Pending, true)]
    [InlineData(PaymentStatus.Processing, true)]
    [InlineData(PaymentStatus.Unknown, true)]
    [InlineData(PaymentStatus.Approved, false)]
    [InlineData(PaymentStatus.Declined, false)]
    [InlineData(PaymentStatus.Reversed, false)]
    [InlineData(PaymentStatus.PartiallyRefunded, false)]
    [InlineData(PaymentStatus.Refunded, false)]
    public void IsInFlight_ReturnsExpected(PaymentStatus status, bool expected)
    {
        Assert.Equal(expected, PaymentRules.IsInFlight(status));
    }

    [Theory]
    [InlineData(PaymentStatus.Declined, true)]
    [InlineData(PaymentStatus.Reversed, true)]
    [InlineData(PaymentStatus.Refunded, true)]
    [InlineData(PaymentStatus.Pending, false)]
    [InlineData(PaymentStatus.Processing, false)]
    [InlineData(PaymentStatus.Unknown, false)]
    [InlineData(PaymentStatus.Approved, false)]
    [InlineData(PaymentStatus.PartiallyRefunded, false)]
    public void IsFinal_ReturnsExpected(PaymentStatus status, bool expected)
    {
        Assert.Equal(expected, PaymentRules.IsFinal(status));
    }

    [Theory]
    [InlineData(PaymentStatus.Pending, PaymentStatus.Processing, true)]
    [InlineData(PaymentStatus.Pending, PaymentStatus.Approved, true)]
    [InlineData(PaymentStatus.Pending, PaymentStatus.Declined, true)]
    [InlineData(PaymentStatus.Pending, PaymentStatus.Pending, false)]
    [InlineData(PaymentStatus.Processing, PaymentStatus.Approved, true)]
    [InlineData(PaymentStatus.Processing, PaymentStatus.Declined, true)]
    [InlineData(PaymentStatus.Processing, PaymentStatus.Pending, false)]
    [InlineData(PaymentStatus.Unknown, PaymentStatus.Approved, true)]
    [InlineData(PaymentStatus.Unknown, PaymentStatus.Declined, true)]
    [InlineData(PaymentStatus.Approved, PaymentStatus.Reversed, true)]
    [InlineData(PaymentStatus.Approved, PaymentStatus.Refunded, true)]
    [InlineData(PaymentStatus.Approved, PaymentStatus.PartiallyRefunded, true)]
    [InlineData(PaymentStatus.Approved, PaymentStatus.Declined, false)]
    [InlineData(PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded, true)]
    [InlineData(PaymentStatus.PartiallyRefunded, PaymentStatus.Reversed, false)]
    [InlineData(PaymentStatus.Declined, PaymentStatus.Approved, false)]
    [InlineData(PaymentStatus.Reversed, PaymentStatus.Approved, false)]
    [InlineData(PaymentStatus.Refunded, PaymentStatus.Approved, false)]
    public void CanTransition_EnforcesForwardOnlyLifecycle(PaymentStatus from, PaymentStatus to, bool expected)
    {
        Assert.Equal(expected, PaymentRules.CanTransition(from, to));
    }

    [Theory]
    [InlineData(PaymentStatus.Approved, true)]
    [InlineData(PaymentStatus.PartiallyRefunded, true)]
    [InlineData(PaymentStatus.Pending, true)]
    [InlineData(PaymentStatus.Processing, true)]
    [InlineData(PaymentStatus.Unknown, true)]
    [InlineData(PaymentStatus.Declined, false)]
    [InlineData(PaymentStatus.Reversed, false)]
    [InlineData(PaymentStatus.Refunded, false)]
    public void CanRefundFrom_ReturnsExpected(PaymentStatus status, bool expected)
    {
        Assert.Equal(expected, PaymentRules.CanRefundFrom(status));
    }
}
