using Veridian_Payments.Payments.Application.DTOS.Notifications;

namespace Veridian_Payments.Payments.Application.Interfaces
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
