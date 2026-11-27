namespace Zapper_Technical_Test.Payments.Application.DTOS.Payments
{
    public sealed record PaymentStatusResponseDto
    {
        public Guid PaymentId { get; init; }

        public string AppPaymentId { get; init; } = string.Empty;

        public string TransactionId { get; init; } = string.Empty;

        public string Status { get; init; } = string.Empty;

        public long Amount { get; init; }

        /// <summary>Total refunded so far; the original Amount is never reduced.</summary>
        public long RefundedAmount { get; init; }

        public string CurrencyCode { get; init; } = "ZAR";

        public string? ResponseCode { get; init; }

        public DateTime CreatedAtUtc { get; init; }

        public DateTime UpdatedAtUtc { get; init; }
    }
}
