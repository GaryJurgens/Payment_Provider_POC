namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    // Monetary values are long, in the lowest currency unit (1999 = R19.99).
    public class Payment
    {
        public Guid PaymentId { get; set; }

        public Guid AppPaymentId { get; set; }

        public Guid CustomerId { get; set; }

        public Guid SubMerchantId { get; set; }

        public Guid StoredCardId { get; set; }

        /// <summary>The Acme TransactionID. Generated once and never changed or regenerated.</summary>
        public Guid AcmeTransactionId { get; set; }

        /// <summary>Acme OrderNumber. Its first 12 characters are the RRN.</summary>
        public string OrderNumber { get; set; } = "";

        /// <summary>RRN, the first 12 characters of OrderNumber. Unique across the account.</summary>
        public string RetrievalReferenceNumber { get; set; } = "";

        /// <summary>Original payment amount. Never modified by refunds.</summary>
        public long Amount { get; set; }

        public long? AuthorisedAmount { get; set; }

        /// <summary>Total refunded so far (partial refunds supported). Kept apart from Amount.</summary>
        public long RefundedAmount { get; set; }

        public string CurrencyCode { get; set; } = "ZAR";

        public PaymentStatus Status { get; set; }

        public string? AcmeResponseCode { get; set; }

        public string? AcmeResponseDescription { get; set; }

        public string? AcmeAuthCode { get; set; }

        public string? AcmeReconId { get; set; }

        public DateTime CreatedAtUtc { get; set; }

        public DateTime UpdatedAtUtc { get; set; }

        /// <summary>Optimistic concurrency token, incremented on every change.</summary>
        public int Version { get; set; }

        public Customer Customer { get; set; } = null!;

        public SubMerchant SubMerchant { get; set; } = null!;

        public StoredCard StoredCard { get; set; } = null!;

        public ICollection<PaymentEvent> Events { get; set; }
            = new List<PaymentEvent>();

        public long RemainingRefundable => Amount - RefundedAmount;

        public void Touch()
        {
            UpdatedAtUtc = DateTime.UtcNow;
            Version++;
        }

        /// <summary>Moves to <paramref name="next"/> only if the transition is legal.</summary>
        public bool TryTransition(PaymentStatus next)
        {
            if (!PaymentRules.CanTransition(Status, next))
            {
                return false;
            }

            Status = next;
            Touch();
            return true;
        }

        /// <summary>
        /// A Switch reversal. Allowed from Approved, or from an in-flight state
        /// (the reversal arrived before the approval was recorded).
        /// </summary>
        public bool TryApplyReversal(out string? rejectReason)
        {
            if (!TryTransition(PaymentStatus.Reversed))
            {
                rejectReason = $"Reversal ignored: payment is {Status}.";
                return false;
            }

            AuthorisedAmount ??= Amount;
            rejectReason = null;
            return true;
        }

        /// <summary>A Switch refund, possibly partial. Accumulates in RefundedAmount.</summary>
        public bool TryApplyRefund(long refundAmount, out string? rejectReason)
        {
            if (refundAmount <= 0)
            {
                rejectReason = "Refund amount must be greater than zero.";
                return false;
            }

            if (!PaymentRules.CanRefundFrom(Status))
            {
                rejectReason = $"Refund ignored: payment is {Status}.";
                return false;
            }

            if (refundAmount > RemainingRefundable)
            {
                rejectReason =
                    $"Refund of {refundAmount} exceeds refundable balance {RemainingRefundable}.";
                return false;
            }

            RefundedAmount += refundAmount;
            AuthorisedAmount ??= Amount;

            var target = RefundedAmount == Amount
                ? PaymentStatus.Refunded
                : PaymentStatus.PartiallyRefunded;

            if (Status == target)
            {
                Touch();
            }
            else
            {
                // Legal by CanRefundFrom; set directly.
                Status = target;
                Touch();
            }

            rejectReason = null;
            return true;
        }
    }
}
