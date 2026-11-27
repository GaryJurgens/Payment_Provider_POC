namespace Zapper_Technical_Test.Payments.Application.DTOS.Reports
{
    public sealed record DailyPaymentSummaryDto
    {
        public DateOnly Date { get; init; }

        public List<DailyPaymentSummaryItemDto> Items { get; init; }
            = [];
    }
}
