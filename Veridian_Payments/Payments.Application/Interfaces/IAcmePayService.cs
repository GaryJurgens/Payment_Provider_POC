using Veridian_Payments.Payments.Application.DTOS.Acme;

namespace Veridian_Payments.Payments.Application.Interfaces
{
    public interface IAcmePayService
    {
        Task<AcmeRttqResponseDto?> QueryTransactionAsync(string transactionId, CancellationToken cancellationToken);
        Task<AcmePaymentResponseDto> SubmitPaymentAsync(AcmePaymentRequestDto request, CancellationToken cancellationToken);
    }
}