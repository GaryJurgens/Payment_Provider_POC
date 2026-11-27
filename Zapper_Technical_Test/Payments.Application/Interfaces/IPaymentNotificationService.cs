using Zapper_Technical_Test.Payments.Application.DTOS.Notifications;

namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IPaymentNotificationService
    {
        /// <param name="rawPayload">Original request body, stored for audit.</param>
        Task ProcessPaymentAdviceAsync(
            AcmePaymentAdviceDto notification,
            CancellationToken cancellationToken,
            string? rawPayload = null);

        /// <param name="rawPayload">Original request body, stored for audit.</param>
        Task ProcessTransactionStatusAsync(
            AcmeTransactionStatusDto notification,
            CancellationToken cancellationToken,
            string? rawPayload = null);
    }
}
