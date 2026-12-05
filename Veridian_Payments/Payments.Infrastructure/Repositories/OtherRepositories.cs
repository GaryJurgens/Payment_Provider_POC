using Microsoft.EntityFrameworkCore;
using Veridian_Payments.Payments.Infrastructure.Domain.Entities;
using Veridian_Payments.Payments.Infrastructure.Persistence;

namespace Veridian_Payments.Payments.Infrastructure.Repositories
{
    public interface ICustomerRepository
    {
        /// <summary>Loads the customer with their stored cards.</summary>
        Task<Customer?> GetByIdAsync(Guid customerId, CancellationToken cancellationToken);
    }

    public interface ISubMerchantRepository
    {
        Task<SubMerchant?> GetByIdAsync(Guid subMerchantId, CancellationToken cancellationToken);
    }

    public interface IPaymentNotificationRepository
    {
        Task<bool> ExistsAsync(string externalEventId, CancellationToken cancellationToken);

        Task AddAsync(Notification notification, CancellationToken cancellationToken);
    }

    public sealed class CustomerRepository : ICustomerRepository
    {
        private readonly PaymentsDbContext _context;

        public CustomerRepository(PaymentsDbContext context) => _context = context;

        public Task<Customer?> GetByIdAsync(Guid customerId, CancellationToken cancellationToken) =>
            _context.Customers
                .Include(c => c.StoredCards)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);
    }

    public sealed class SubMerchantRepository : ISubMerchantRepository
    {
        private readonly PaymentsDbContext _context;

        public SubMerchantRepository(PaymentsDbContext context) => _context = context;

        public Task<SubMerchant?> GetByIdAsync(Guid subMerchantId, CancellationToken cancellationToken) =>
            _context.SubMerchants
                .FirstOrDefaultAsync(s => s.SubMerchantId == subMerchantId, cancellationToken);
    }

    public sealed class PaymentNotificationRepository : IPaymentNotificationRepository
    {
        private readonly PaymentsDbContext _context;

        public PaymentNotificationRepository(PaymentsDbContext context) => _context = context;

        public Task<bool> ExistsAsync(string externalEventId, CancellationToken cancellationToken) =>
            _context.Notifications
                .AsNoTracking()
                .AnyAsync(n => n.ExternalEventId == externalEventId, cancellationToken);

        public async Task AddAsync(Notification notification, CancellationToken cancellationToken)
        {
            await _context.Notifications.AddAsync(notification, cancellationToken);
        }
    }
}
