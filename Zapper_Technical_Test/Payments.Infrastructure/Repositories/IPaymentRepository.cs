using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Infrastructure.Repositories
{
    public interface IPaymentRepository
    {
        Task<Payment?> GetByAppPaymentIdAsync(string appPaymentId, CancellationToken cancellationToken);
        Task<Payment?> GetByIdAsync(Guid paymentId, CancellationToken cancellationToken);

        Task<Payment?> GetByTransactionIdAsync(
   string transactionId,
   CancellationToken cancellationToken);

        Task<Payment?> GetByRetrievalReferenceNumberAsync(
            string rrn,
            CancellationToken cancellationToken);

        Task UpdateAsync(
            Payment payment,
            CancellationToken cancellationToken);

        Task AddPaymentEventAsync(
            Payment payment,
            string eventType,
            string resultCode,
            CancellationToken cancellationToken);
    }
}