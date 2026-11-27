namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    public sealed record AcmePaymentRequestBodyDto
    {
        public string MerchantID { get; init; } = string.Empty;

        public string TransactionID { get; init; } = string.Empty;

        public string OrderNumber { get; init; } = string.Empty;

        public long Amount { get; init; }

        public string CurrencyCode { get; init; } = "ZAR";

        public string PaymentService { get; init; }
            = "CardNotPresent";

        public AcmeCardDto Card { get; init; } = new();

        public string CardOnFileScenario { get; init; } = "CIT";

        public string SubMerchantID { get; init; } = string.Empty;

        public string MerchantCategoryCode { get; init; } = string.Empty;

        public string CardAcceptorName { get; init; } = string.Empty;

        public string Email { get; init; } = string.Empty;
    }
}
