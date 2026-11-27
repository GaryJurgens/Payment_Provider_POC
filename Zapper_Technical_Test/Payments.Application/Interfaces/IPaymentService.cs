using Zapper_Technical_Test.Payments.Application.DTOS.Payments;

namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IPaymentService
    {
        Task<CreatePaymentResponseDto> CreatePaymentAsync(
            CreatePaymentRequestDto request,
            CancellationToken cancellationToken);
    }
}
