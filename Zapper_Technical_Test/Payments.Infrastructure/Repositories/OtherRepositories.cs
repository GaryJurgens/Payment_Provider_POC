using Microsoft.EntityFrameworkCore;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;

namespace Zapper_Technical_Test.Payments.Infrastructure.Repositories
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
        private readonly ZapperDBContext _context;

        public CustomerRepository(ZapperDBContext context) => _context = context;

        public Task<Customer?> GetByIdAsync(Guid customerId, CancellationToken cancellationToken) =>
            _context.Customers
                .Include(c => c.StoredCards)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);
    }

    public sealed class SubMerchantRepository : ISubMerchantRepository
    {
        private readonly ZapperDBContext _context;

        public SubMerchantRepository(ZapperDBContext context) => _context = context;

        public Task<SubMerchant?> GetByIdAsync(Guid subMerchantId, CancellationToken cancellationToken) =>
            _context.SubMerchants
                .FirstOrDefaultAsync(s => s.SubMerchantId == subMerchantId, cancellationToken);
    }

    public sealed class PaymentNotificationRepository : IPaymentNotificationRepository
    {
        private readonly ZapperDBContext _context;

        public PaymentNotificationRepository(ZapperDBContext context) => _context = context;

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
