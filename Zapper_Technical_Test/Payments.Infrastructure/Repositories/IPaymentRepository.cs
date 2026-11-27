using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Infrastructure.Repositories
{
    public sealed record PaymentEventSummaryRow(
        Guid SubMerchantId,
        string TradingName,
        string CurrencyCode,
        string EventType,
        PaymentStatus PreviousStatus,
        PaymentStatus NewStatus,
        long Amount);

    /// <summary>
    /// Persistence operations only add/read entities. Saving is done through
    /// IUnitOfWork so multiple changes commit atomically.
    /// Loaded payments are tracked so changes are persisted on SaveChanges.
    /// </summary>
    public interface IPaymentRepository
    {
        Task<Payment?> GetByAppPaymentIdAsync(Guid appPaymentId, CancellationToken cancellationToken);

        Task<Payment?> GetByIdAsync(Guid paymentId, CancellationToken cancellationToken);

        Task<Payment?> GetByAcmeTransactionIdAsync(Guid acmeTransactionId, CancellationToken cancellationToken);

        Task<Payment?> GetByRetrievalReferenceNumberAsync(string rrn, CancellationToken cancellationToken);

        /// <summary>In-flight (Pending/Processing/Unknown) payments not updated since the cut-off.</summary>
        Task<IReadOnlyList<Payment>> GetStaleInFlightAsync(
            DateTime updatedBeforeUtc,
            int take,
            CancellationToken cancellationToken);

        Task AddAsync(Payment payment, CancellationToken cancellationToken);

        Task AddPaymentEventAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken);

        Task<IReadOnlyList<PaymentEventSummaryRow>> GetEventSummaryRowsAsync(
            DateTime fromUtcInclusive,
            DateTime toUtcExclusive,
            CancellationToken cancellationToken);
    }
}
