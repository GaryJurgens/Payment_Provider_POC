using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Payments.Tests;

public class PaymentDomainTests
{
    private static Payment NewPayment(PaymentStatus status = PaymentStatus.Pending, long amount = 1999) =>
        new() { Amount = amount, Status = status };

    [Fact]
    public void Approved_can_be_reversed()
    {
        var p = NewPayment(PaymentStatus.Approved);
        Assert.True(p.TryApplyReversal(out _));
        Assert.Equal(PaymentStatus.Reversed, p.Status);
    }

    [Fact]
    public void Late_approval_advice_never_overwrites_a_reversal()
    {
        var p = NewPayment(PaymentStatus.Reversed);
        Assert.False(p.TryTransition(PaymentStatus.Approved));
        Assert.Equal(PaymentStatus.Reversed, p.Status);
    }

    [Fact]
    public void Duplicate_approval_is_a_no_op()
    {
        var p = NewPayment(PaymentStatus.Approved);
        Assert.False(p.TryTransition(PaymentStatus.Approved));
    }

    [Fact]
    public void Reversal_arriving_before_approval_is_accepted_then_approval_is_ignored()
    {
        var p = NewPayment(PaymentStatus.Unknown);
        Assert.True(p.TryApplyReversal(out _));
        Assert.False(p.TryTransition(PaymentStatus.Approved));
        Assert.Equal(PaymentStatus.Reversed, p.Status);
    }

    [Fact]
    public void Declined_is_terminal()
    {
        var p = NewPayment(PaymentStatus.Declined);
        Assert.False(p.TryTransition(PaymentStatus.Approved));
    }

    [Fact]
    public void Partial_refunds_accumulate_and_finish_as_refunded()
    {
        var p = NewPayment(PaymentStatus.Approved, 1000);

        Assert.True(p.TryApplyRefund(400, out _));
        Assert.Equal(PaymentStatus.PartiallyRefunded, p.Status);
        Assert.Equal(400, p.RefundedAmount);

        Assert.True(p.TryApplyRefund(600, out _));
        Assert.Equal(PaymentStatus.Refunded, p.Status);
        Assert.Equal(1000, p.Amount); // original amount untouched
    }

    [Fact]
    public void Refund_above_balance_is_rejected()
    {
        var p = NewPayment(PaymentStatus.Approved, 1000);
        Assert.False(p.TryApplyRefund(1001, out var reason));
        Assert.NotNull(reason);
        Assert.Equal(0, p.RefundedAmount);
    }

    [Fact]
    public void Declined_payment_cannot_be_refunded()
    {
        var p = NewPayment(PaymentStatus.Declined);
        Assert.False(p.TryApplyRefund(100, out _));
    }
}
