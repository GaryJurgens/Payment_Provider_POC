namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    public sealed record AcmePaymentResponseBodyDto
    {
        public string TransactionID { get; init; } = string.Empty;

        public string OrderNumber { get; init; } = string.Empty;

        public string? ReconID { get; init; }

        public string? RetrievalReferenceNumber { get; init; }

        public string? AuthCode { get; init; }

        public long? AuthAmount { get; init; }

        public string TransactionStatus { get; init; } = string.Empty;

        public AcmeResponseDetailDto ResponseDetail { get; init; }
            = new();
    }
}
