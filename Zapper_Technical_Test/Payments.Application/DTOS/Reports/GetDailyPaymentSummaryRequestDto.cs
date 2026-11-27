namespace Zapper_Technical_Test.Payments.Application.DTOS.Reports
{
    public sealed record GetDailyPaymentSummaryRequestDto
    {
        /// <summary>UTC date, e.g. 2026-11-27.</summary>
        public DateOnly Date { get; init; }
    }
}
