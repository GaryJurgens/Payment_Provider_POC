using Microsoft.EntityFrameworkCore;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;

namespace Zapper_Technical_Test.Payments.Infrastructure.Repositories
{
    public sealed class PaymentRepository : IPaymentRepository
    {
        private readonly ZapperDBContext _context;

        public PaymentRepository(ZapperDBContext context)
        {
            _context = context;
        }

        public Task<Payment?> GetByIdAsync(Guid paymentId, CancellationToken cancellationToken) =>
            _context.Payments.FirstOrDefaultAsync(p => p.PaymentId == paymentId, cancellationToken);

        public Task<Payment?> GetByAppPaymentIdAsync(Guid appPaymentId, CancellationToken cancellationToken) =>
            _context.Payments.FirstOrDefaultAsync(p => p.AppPaymentId == appPaymentId, cancellationToken);

        public Task<Payment?> GetByAcmeTransactionIdAsync(Guid acmeTransactionId, CancellationToken cancellationToken) =>
            _context.Payments.FirstOrDefaultAsync(p => p.AcmeTransactionId == acmeTransactionId, cancellationToken);

        public Task<Payment?> GetByRetrievalReferenceNumberAsync(string rrn, CancellationToken cancellationToken) =>
            _context.Payments.FirstOrDefaultAsync(p => p.RetrievalReferenceNumber == rrn, cancellationToken);

        public async Task<IReadOnlyList<Payment>> GetStaleInFlightAsync(
            DateTime updatedBeforeUtc,
            int take,
            CancellationToken cancellationToken)
        {
            return await _context.Payments
                .Where(p => p.UpdatedAtUtc < updatedBeforeUtc
                         && (p.Status == Domain.PaymentStatus.Pending
                          || p.Status == Domain.PaymentStatus.Processing
                          || p.Status == Domain.PaymentStatus.Unknown))
                .OrderBy(p => p.UpdatedAtUtc)
                .Take(take)
                .ToListAsync(cancellationToken);
        }

        public async Task AddAsync(Payment payment, CancellationToken cancellationToken)
        {
            await _context.Payments.AddAsync(payment, cancellationToken);
        }

        public async Task AddPaymentEventAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken)
        {
            await _context.PaymentEvents.AddAsync(paymentEvent, cancellationToken);
        }

        public async Task<IReadOnlyList<PaymentEventSummaryRow>> GetEventSummaryRowsAsync(
            DateTime fromUtcInclusive,
            DateTime toUtcExclusive,
            CancellationToken cancellationToken)
        {
            return await _context.PaymentEvents
                .AsNoTracking()
                .Where(e => e.EventDateTimeUtc >= fromUtcInclusive
                         && e.EventDateTimeUtc < toUtcExclusive)
                .Select(e => new PaymentEventSummaryRow(
                    e.Payment.SubMerchantId,
                    e.Payment.SubMerchant.TradingName,
                    e.CurrencyCode,
                    e.EventType,
                    e.PreviousStatus,
                    e.NewStatus,
                    e.Amount))
                .ToListAsync(cancellationToken);
        }
    }
}
