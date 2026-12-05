using Veridian_Payments.Payments.Application.DTOS.Payments;

namespace Veridian_Payments.Payments.Application.Interfaces
{
    public interface IPaymentService
    {
        Task<CreatePaymentResponseDto> CreatePaymentAsync(
            CreatePaymentRequestDto request,
            CancellationToken cancellationToken);
    }
}
