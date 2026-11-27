namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    public sealed record AcmePaymentResponseBodyDto
    {
        public string TransactionID { get; init; } = string.Empty;

        public string OrderNumber { get; init; } = string.Empty;

        public string TransactionStatus { get; init; } = string.Empty;

        public AcmeResponseDetailDto ResponseDetail { get; init; }
            = new();
    }
}
