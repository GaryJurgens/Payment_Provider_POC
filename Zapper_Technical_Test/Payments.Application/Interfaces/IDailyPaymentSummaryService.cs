using Zapper_Technical_Test.Payments.Application.DTOS.Reports;

namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IDailyPaymentSummaryService
    {
        Task<DailyPaymentSummaryDto> GetSummaryAsync(
            DateOnly date,
            CancellationToken cancellationToken);
    }
}
