using Veridian_Payments.Payments.Application.DTOS.Reports;

namespace Veridian_Payments.Payments.Application.Interfaces
{
    public interface IDailyPaymentSummaryService
    {
        Task<DailyPaymentSummaryDto> GetSummaryAsync(
            DateOnly date,
            CancellationToken cancellationToken);
    }
}
