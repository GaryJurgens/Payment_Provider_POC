using Zapper_Technical_Test.Payments.Application.DTOS.Reports;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    /// <summary>
    /// Daily summary by UTC date, sub-merchant and currency, built from the
    /// payment event log (so each outcome is counted on the day it happened).
    /// </summary>
    public sealed class DailyPaymentSummaryService : IDailyPaymentSummaryService
    {
        private readonly IPaymentRepository _paymentRepository;

        public DailyPaymentSummaryService(IPaymentRepository paymentRepository)
        {
            _paymentRepository = paymentRepository;
        }

        public async Task<DailyPaymentSummaryDto> GetSummaryAsync(
            DateOnly date,
            CancellationToken cancellationToken)
        {
            var from = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var rows = await _paymentRepository.GetEventSummaryRowsAsync(
                from, from.AddDays(1), cancellationToken);

            var items = rows
                .GroupBy(r => new { r.SubMerchantId, r.TradingName, r.CurrencyCode })
                .Select(g =>
                {
                    var approved = g.Where(r => IsOutcome(r, PaymentStatus.Approved)).ToList();
                    var declined = g.Where(r => IsOutcome(r, PaymentStatus.Declined)).ToList();
                    var reversals = g.Where(r => r.EventType == PaymentEventTypes.Reversal).ToList();
                    var refunds = g.Where(r => r.EventType == PaymentEventTypes.Refund).ToList();

                    return new DailyPaymentSummaryItemDto
                    {
                        SubMerchantId = g.Key.SubMerchantId,
                        TradingName = g.Key.TradingName,
                        CurrencyCode = g.Key.CurrencyCode,
                        ApprovedCount = approved.Count,
                        ApprovedTotal = approved.Sum(r => r.Amount),
                        DeclinedCount = declined.Count,
                        DeclinedTotal = declined.Sum(r => r.Amount),
                        ReversalCount = reversals.Count,
                        ReversalTotal = reversals.Sum(r => r.Amount),
                        RefundCount = refunds.Count,
                        RefundTotal = refunds.Sum(r => r.Amount)
                    };
                })
                .OrderBy(i => i.TradingName)
                .ThenBy(i => i.CurrencyCode)
                .ToList();

            return new DailyPaymentSummaryDto { Date = date, Items = items };
        }

        // Counts the event that moved a payment into Approved/Declined once.
        private static bool IsOutcome(PaymentEventSummaryRow row, PaymentStatus outcome) =>
            row.EventType is PaymentEventTypes.AcmeResponse or PaymentEventTypes.PaymentAdvice
            && row.NewStatus == outcome
            && row.PreviousStatus != outcome;
    }
}
