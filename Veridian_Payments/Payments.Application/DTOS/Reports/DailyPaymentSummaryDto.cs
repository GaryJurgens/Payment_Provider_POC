namespace Veridian_Payments.Payments.Application.DTOS.Reports
{
    public sealed record DailyPaymentSummaryDto
    {
        public DateOnly Date { get; init; }

        public List<DailyPaymentSummaryItemDto> Items { get; init; }
            = [];
    }
}
