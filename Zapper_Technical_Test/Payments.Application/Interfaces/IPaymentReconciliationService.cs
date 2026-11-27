using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public interface IPaymentReconciliationService
    {
        /// <summary>
        /// Resolves an in-flight payment using Acme's Real Time Transaction Query.
        /// Never throws for Acme/database failures (they are logged); returns true if the state changed.
        /// </summary>
        Task<bool> ReconcileAsync(Payment payment, CancellationToken cancellationToken);

        /// <summary>Reconciles a batch of stale payments; returns how many changed.</summary>
        Task<int> ReconcileStaleAsync(CancellationToken cancellationToken);
    }
}
