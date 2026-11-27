using Microsoft.EntityFrameworkCore;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Infrastructure.Persistence
{
    /// <summary>
    /// Demo data with fixed IDs so the README examples work. Idempotent.
    /// </summary>
    public static class SeedData
    {
        public static readonly Guid AliceId = Guid.Parse("11111111-1111-7111-8111-111111111111");
        public static readonly Guid BobId = Guid.Parse("22222222-2222-7222-8222-222222222222");
        public static readonly Guid CafeId = Guid.Parse("aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa");
        public static readonly Guid BooksId = Guid.Parse("bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb");

        public static async Task InitialiseAsync(ZapperDBContext db, CancellationToken ct = default)
        {
            // No migrations in this assignment: create the schema if missing.
            await db.Database.EnsureCreatedAsync(ct);

            if (await db.SubMerchants.AnyAsync(ct))
            {
                return;
            }

            var now = DateTime.UtcNow;

            db.SubMerchants.AddRange(
                new SubMerchant
                {
                    SubMerchantId = CafeId,
                    ZapperMerchantId = "ZAP0004182",
                    TradingName = "Cafe del Sol",
                    City = "Cape Town",
                    Region = "WC",
                    Country = "ZA",
                    MerchantCategoryCode = "5812"
                },
                new SubMerchant
                {
                    SubMerchantId = BooksId,
                    ZapperMerchantId = "ZAP0004999",
                    TradingName = "Book Nook",
                    City = "Johannesburg",
                    Region = "GP",
                    Country = "ZA",
                    MerchantCategoryCode = "5942"
                });

            db.Customers.AddRange(
                new Customer { CustomerId = AliceId, Email = "alice@example.com", CreatedAtUtc = now },
                new Customer { CustomerId = BobId, Email = "bob@example.com", CreatedAtUtc = now });

            db.StoredCards.AddRange(
                new StoredCard { StoredCardId = Medo.Uuid7.NewGuid(), CustomerId = AliceId, AcmeToken = "4f2a8c9e1b7d3560" },
                new StoredCard { StoredCardId = Medo.Uuid7.NewGuid(), CustomerId = BobId, AcmeToken = "9d1c7e3a5b2f8460" });

            await db.SaveChangesAsync(ct);
        }
    }
}
