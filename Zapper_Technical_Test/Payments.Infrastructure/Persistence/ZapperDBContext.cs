using Microsoft.EntityFrameworkCore;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Infrastructure.Persistence
{
    public class ZapperDBContext : DbContext
    {
        public ZapperDBContext(DbContextOptions<ZapperDBContext> options)
            : base(options)
        {
        }

        public DbSet<AcmeRequestLog> AcmeRequestLogs => Set<AcmeRequestLog>();

        public DbSet<Customer> Customers => Set<Customer>();

        public DbSet<Notification> Notifications => Set<Notification>();

        public DbSet<Payment> Payments => Set<Payment>();

        public DbSet<PaymentEvent> PaymentEvents => Set<PaymentEvent>();

        public DbSet<StoredCard> StoredCards => Set<StoredCard>();

        public DbSet<SubMerchant> SubMerchants => Set<SubMerchant>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AcmeRequestLog>(entity =>
            {
                entity.HasKey(x => x.AcmeRequestLogId);
                entity.HasIndex(x => x.PaymentId);

                entity.HasOne<Payment>()
                    .WithMany()
                    .HasForeignKey(x => x.PaymentId);
            });

            modelBuilder.Entity<Customer>(entity =>
            {
                entity.HasKey(x => x.CustomerId);
            });

            modelBuilder.Entity<Notification>(entity =>
            {
                entity.HasKey(x => x.NotificationId);
                entity.HasIndex(x => x.ExternalEventId);
                entity.HasIndex(x => x.PaymentId);

                entity.HasOne<Payment>()
                    .WithMany()
                    .HasForeignKey(x => x.PaymentId);
            });

            modelBuilder.Entity<Payment>(entity =>
            {
                entity.HasKey(x => x.PaymentId);
                entity.HasIndex(x => x.AppPaymentId);
                entity.HasIndex(x => x.CustomerId);
                entity.HasIndex(x => x.SubMerchantId);
                entity.HasIndex(x => x.StoredCardId);
                entity.HasIndex(x => x.AcmeTransactionId);

                entity.HasOne(x => x.Customer)
                    .WithMany(x => x.Payments)
                    .HasForeignKey(x => x.CustomerId);

                entity.HasOne(x => x.SubMerchant)
                    .WithMany(x => x.Payments)
                    .HasForeignKey(x => x.SubMerchantId);

                entity.HasOne(x => x.StoredCard)
                    .WithMany()
                    .HasForeignKey(x => x.StoredCardId);
            });

            modelBuilder.Entity<PaymentEvent>(entity =>
            {
                entity.HasKey(x => x.PayemntEventId);
                entity.HasIndex(x => x.PaymentId);
                entity.HasIndex(x => x.ExternalEventId);

                entity.HasOne(x => x.Payment)
                    .WithMany(x => x.Events)
                    .HasForeignKey(x => x.PaymentId);
            });

            modelBuilder.Entity<StoredCard>(entity =>
            {
                entity.HasKey(x => x.StoredCardId);
                entity.HasIndex(x => x.CustomerId);

                entity.HasOne(x => x.Customer)
                    .WithMany(x => x.StoredCards)
                    .HasForeignKey(x => x.CustomerId);
            });

            modelBuilder.Entity<SubMerchant>(entity =>
            {
                entity.HasKey(x => x.SubMerchantId);
            });
            modelBuilder.Entity<Notification>(entity =>
            {
                entity.HasIndex(x => x.ProviderEventId)
                    .IsUnique();
            }); // This protects against concurrent duplicate deliveries.
        }
    }
}
