namespace Zapper_Technical_Test.Payments.Application.DTOS.Notifications
{
    public sealed record AcmeTransactionStatusDto
    {
        public string TransactionUUID { get; init; } = string.Empty;

        public string TransactionType { get; init; } = string.Empty;

        public DateTime TransactionDateTime { get; init; }

        public string Rrn { get; init; } = string.Empty;

        public long TransactionAmount { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;

        public string TxResultCode { get; init; } = string.Empty;

        public bool IsApproved { get; init; }
    }
}
