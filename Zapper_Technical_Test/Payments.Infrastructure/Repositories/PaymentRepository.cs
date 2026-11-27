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

        public Task<Payment?> GetByIdAsync(
            Guid paymentId,
            CancellationToken cancellationToken)
        {
            return _context.Payments
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    payment => payment.Id == paymentId,
                    cancellationToken);
        }

        public Task<Payment?> GetByAppPaymentIdAsync(
            string appPaymentId,
            CancellationToken cancellationToken)
        {
            return _context.Payments
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    payment =>
                        payment.AppPaymentId == appPaymentId,
                    cancellationToken);
        }
       
    }
}
