using Veridian_Payments.Payments.Application.DTOS.Payments;

namespace Veridian_Payments.Payments.Application.Interfaces
{
    public interface IPaymentStatusService
    {
        Task<PaymentStatusResponseDto?> GetStatusAsync(Guid paymentId, CancellationToken cancellationToken);
        Task<PaymentStatusResponseDto?> GetStatusByAppPaymentIdAsync(string appPaymentId, CancellationToken cancellationToken);
    }
}