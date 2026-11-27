namespace Zapper_Technical_Test.Payments.Infrastructure.AcmePay
{
    public sealed class AcmePayOptions
    {
        public const string SectionName = "Acme";

        public string BaseUrl { get; set; } = string.Empty;

        public string MerchantId { get; set; } = string.Empty;

        public string ApiKey { get; set; } = string.Empty;

        public int TimeoutSeconds { get; set; } = 30;

        public string PaymentEndpoint { get; set; } =
            "/payments";

        public string TransactionQueryEndpoint { get; set; } =
            "/transactions/{transactionId}";
    }
}
