using Zapper_Technical_Test.Payments.Application.DTOS.Acme;

namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IAcmePayService
    {
        Task<AcmeRttqResponseDto?> QueryTransactionAsync(string transactionId, CancellationToken cancellationToken);
        Task<AcmePaymentResponseDto> SubmitPaymentAsync(AcmePaymentRequestDto request, CancellationToken cancellationToken);
    }
}