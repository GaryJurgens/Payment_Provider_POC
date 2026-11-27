namespace Zapper_Technical_Test.Payments.Application.DTOS.Notifications
{
    public sealed record AcmePaymentAdviceDto
    {
        public string RequestType { get; init; } = string.Empty;

        public string MerchantID { get; init; } = string.Empty;

        public string TransactionID { get; init; } = string.Empty;

        public DateTime? TransactionDateTime { get; init; }

        public string? OrderNumber { get; init; }

        public string? ReconID { get; init; }

        public string RetrievalReferenceNumber { get; init; }
            = string.Empty;

        public string SystemsTraceAuditNumber { get; init; }
            = string.Empty;

        public long Amount { get; init; }

        public string? CurrencyCode { get; init; }

        public string PaymentService { get; init; } = string.Empty;

        public string TransactionStatus { get; init; } = string.Empty;

        public string ResponseSource { get; init; } = string.Empty;

        public string ResponseCode { get; init; } = string.Empty;

        public string? ResponseDescription { get; init; }

        public string? AuthCode { get; init; }

        public string? MaskedCardNumber { get; init; }

        public string CommProtocol { get; init; } = string.Empty;
    }
}
