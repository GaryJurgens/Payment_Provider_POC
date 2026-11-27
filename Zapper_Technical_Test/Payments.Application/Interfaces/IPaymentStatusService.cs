using Zapper_Technical_Test.Payments.Application.DTOS.Payments;

namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IPaymentStatusService
    {
        Task<PaymentStatusResponseDto?> GetStatusAsync(Guid paymentId, CancellationToken cancellationToken);
        Task<PaymentStatusResponseDto?> GetStatusByAppPaymentIdAsync(string appPaymentId, CancellationToken cancellationToken);
    }
}