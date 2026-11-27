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

        public DbSet<ApplicationLog> ApplicationLogs => Set<ApplicationLog>();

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

            modelBuilder.Entity<ApplicationLog>(entity =>
            {
                entity.HasKey(x => x.ApplicationLogId);
                entity.Property(x => x.ApplicationLogId).ValueGeneratedOnAdd();
                entity.Property(x => x.Level).HasMaxLength(20);
                entity.Property(x => x.Category).HasMaxLength(200);
                entity.Property(x => x.TraceId).HasMaxLength(64);
                entity.Property(x => x.RequestMethod).HasMaxLength(16);
                entity.Property(x => x.RequestPath).HasMaxLength(300);

                entity.HasIndex(x => x.TimestampUtc);
                entity.HasIndex(x => x.Level);
                entity.HasIndex(x => x.Category);
                entity.HasIndex(x => x.PaymentId);
                entity.HasIndex(x => x.TraceId);
            });

            modelBuilder.Entity<Customer>(entity =>
            {
                entity.HasKey(x => x.CustomerId);
            });

            modelBuilder.Entity<Notification>(entity =>
            {
                entity.HasKey(x => x.NotificationId);
                entity.Property(x => x.ExternalEventId).HasMaxLength(300);
                entity.HasIndex(x => x.PaymentId);

                // Idempotency: transactionUUID (Switch) or the derived Advice key.
                // Also protects against concurrent duplicate deliveries.
                entity.HasIndex(x => x.ExternalEventId).IsUnique();

                entity.HasOne<Payment>()
                    .WithMany()
                    .HasForeignKey(x => x.PaymentId);
            });

            modelBuilder.Entity<Payment>(entity =>
            {
                entity.HasKey(x => x.PaymentId);
                entity.Property(x => x.OrderNumber).HasMaxLength(50);
                entity.Property(x => x.RetrievalReferenceNumber).HasMaxLength(12);
                entity.Property(x => x.Version).IsConcurrencyToken();

                // Duplicate request protection.
                entity.HasIndex(x => x.AppPaymentId).IsUnique();
                // RRN must be unique across the Acme account.
                entity.HasIndex(x => x.RetrievalReferenceNumber).IsUnique();
                entity.HasIndex(x => x.AcmeTransactionId).IsUnique();
                entity.HasIndex(x => x.CustomerId);
                entity.HasIndex(x => x.SubMerchantId);
                entity.HasIndex(x => x.StoredCardId);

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
                entity.HasIndex(x => x.EventDateTimeUtc);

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
        }
    }
}
