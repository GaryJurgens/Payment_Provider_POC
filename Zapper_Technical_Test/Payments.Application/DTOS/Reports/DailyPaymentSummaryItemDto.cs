namespace Zapper_Technical_Test.Payments.Application.DTOS.Reports
{
    public sealed record DailyPaymentSummaryItemDto
    {
        public Guid SubMerchantId { get; init; }

        public string TradingName { get; init; } = string.Empty;

        public string CurrencyCode { get; init; } = "ZAR";

        public int ApprovedCount { get; init; }

        public long ApprovedTotal { get; init; }

        public int DeclinedCount { get; init; }

        public long DeclinedTotal { get; init; }

        public int ReversalCount { get; init; }

        public long ReversalTotal { get; init; }

        public int RefundCount { get; init; }

        public long RefundTotal { get; init; }
    }
}
