namespace Zapper_Technical_Test.Payments.Infrastructure.Domain
{
    /// <summary>
    /// Safe payment state transitions. The lifecycle only moves forward:
    ///
    ///   Pending -> Processing / Unknown -> Approved | Declined
    ///   Approved -> Reversed | PartiallyRefunded -> Refunded
    ///
    /// Declined (rejected) is the LAST state: once a payment is declined it can never
    /// become Approved, Reversed or Refunded, whatever order notifications arrive in.
    /// Reversed and Refunded are also final, so a late approval Advice can never
    /// overwrite them.
    /// </summary>
    public static class PaymentRules
    {
        public static bool IsInFlight(PaymentStatus status) =>
            status is PaymentStatus.Pending
                or PaymentStatus.Processing
                or PaymentStatus.Unknown;

        /// <summary>No further transition is possible from these states.</summary>
        public static bool IsFinal(PaymentStatus status) =>
            status is PaymentStatus.Declined
                or PaymentStatus.Reversed
                or PaymentStatus.Refunded;

        public static bool CanRefundFrom(PaymentStatus status) =>
            status is PaymentStatus.Approved
                or PaymentStatus.PartiallyRefunded
                || IsInFlight(status); // refund arrived before the approval was recorded

        public static bool CanTransition(PaymentStatus from, PaymentStatus to)
        {
            if (from == to || IsFinal(from))
            {
                return false;
            }

            return from switch
            {
                PaymentStatus.Pending => to != PaymentStatus.Pending,
                PaymentStatus.Processing =>
                    to is not (PaymentStatus.Pending),
                PaymentStatus.Unknown =>
                    to is not (PaymentStatus.Pending),
                PaymentStatus.Approved =>
                    to is PaymentStatus.Reversed
                        or PaymentStatus.Refunded
                        or PaymentStatus.PartiallyRefunded,
                PaymentStatus.PartiallyRefunded =>
                    to is PaymentStatus.Refunded,
                _ => false
            };
        }
    }
}
