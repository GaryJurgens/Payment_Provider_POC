using Veridian_Payments.Payments.Application.Interfaces;

namespace Veridian_Payments.Payments.Infrastructure.Persistence
{
    public sealed class EfUnitOfWork : IUnitOfWork
    {
        private readonly PaymentsDbContext _context;

        public EfUnitOfWork(PaymentsDbContext context) => _context = context;

        public async Task ExecuteInTransactionAsync(
            Func<Task> operation,
            CancellationToken cancellationToken)
        {
            await using var transaction =
                await _context.Database.BeginTransactionAsync(cancellationToken);

            await operation();

            await transaction.CommitAsync(cancellationToken);
        }

        public void ClearTracking() => _context.ChangeTracker.Clear();

        public Task SaveChangesAsync(CancellationToken cancellationToken) =>
            _context.SaveChangesAsync(cancellationToken);
    }
}
