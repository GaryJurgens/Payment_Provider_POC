using Zapper_Technical_Test.Payments.Application.DTOS.Notifications;

namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IPaymentNotificationService
    {
        Task ProcessPaymentAdviceAsync(AcmePaymentAdviceDto notification, CancellationToken cancellationToken);
        Task ProcessTransactionStatusAsync(AcmeTransactionStatusDto notification, CancellationToken cancellationToken);
    }
}