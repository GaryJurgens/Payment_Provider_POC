using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Payments.Tests;

public class DailyPaymentSummaryServiceTests
{
    [Fact]
    public async Task Summarizes_approved_declined_reversals_and_refunds_grouped_by_submerchant_and_currency()
    {
        var cafeId = Medo.Uuid7.NewGuid();
        var booksId = Medo.Uuid7.NewGuid();
        var date = new DateOnly(2026, 11, 27);

        var repo = new StubSummaryRepository(
        [
            // Cafe del Sol - ZAR
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.PaymentCreated, PaymentStatus.Pending, PaymentStatus.Pending, 1000),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.AcmeResponse, PaymentStatus.Pending, PaymentStatus.Approved, 1000),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.PaymentAdvice, PaymentStatus.Unknown, PaymentStatus.Approved, 2500),
            // Duplicate / ignored / timeout events must not be counted
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.PaymentAdvice, PaymentStatus.Approved, PaymentStatus.Approved, 2500),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.PaymentAdvice + PaymentEventTypes.IgnoredSuffix, PaymentStatus.Declined, PaymentStatus.Declined, 9999),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.AcmeTimeout, PaymentStatus.Pending, PaymentStatus.Unknown, 9999),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.AcmeResponse, PaymentStatus.Pending, PaymentStatus.Declined, 500),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.Reversal, PaymentStatus.Approved, PaymentStatus.Reversed, 1000),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.Reversal + PaymentEventTypes.IgnoredSuffix, PaymentStatus.Declined, PaymentStatus.Declined, 500),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.Refund, PaymentStatus.Approved, PaymentStatus.PartiallyRefunded, 700),
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "ZAR", PaymentEventTypes.Refund, PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded, 300),

            // Cafe del Sol - USD (separate currency group)
            new PaymentEventSummaryRow(cafeId, "Cafe del Sol", "USD", PaymentEventTypes.AcmeResponse, PaymentStatus.Pending, PaymentStatus.Approved, 4000),

            // Book Nook - ZAR
            new PaymentEventSummaryRow(booksId, "Book Nook", "ZAR", PaymentEventTypes.AcmeResponse, PaymentStatus.Pending, PaymentStatus.Declined, 1200)
        ]);

        var service = new DailyPaymentSummaryService(repo);
        var summary = await service.GetSummaryAsync(date, CancellationToken.None);

        Assert.Equal(date, summary.Date);
        Assert.Equal(new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc), repo.LastFromUtc);
        Assert.Equal(new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc), repo.LastToUtc);

        // Ordered by TradingName then CurrencyCode: Book Nook (ZAR), Cafe del Sol (USD), Cafe del Sol (ZAR)
        Assert.Equal(3, summary.Items.Count);

        var booksZar = summary.Items[0];
        Assert.Equal(booksId, booksZar.SubMerchantId);
        Assert.Equal("ZAR", booksZar.CurrencyCode);
        Assert.Equal(0, booksZar.ApprovedCount);
        Assert.Equal(1, booksZar.DeclinedCount);
        Assert.Equal(1200, booksZar.DeclinedTotal);

        var cafeUsd = summary.Items[1];
        Assert.Equal(cafeId, cafeUsd.SubMerchantId);
        Assert.Equal("USD", cafeUsd.CurrencyCode);
        Assert.Equal(1, cafeUsd.ApprovedCount);
        Assert.Equal(4000, cafeUsd.ApprovedTotal);

        var cafeZar = summary.Items[2];
        Assert.Equal(cafeId, cafeZar.SubMerchantId);
        Assert.Equal("ZAR", cafeZar.CurrencyCode);
        Assert.Equal(2, cafeZar.ApprovedCount);
        Assert.Equal(3500, cafeZar.ApprovedTotal);
        Assert.Equal(1, cafeZar.DeclinedCount);
        Assert.Equal(500, cafeZar.DeclinedTotal);
        Assert.Equal(1, cafeZar.ReversalCount);
        Assert.Equal(1000, cafeZar.ReversalTotal);
        Assert.Equal(2, cafeZar.RefundCount);
        Assert.Equal(1000, cafeZar.RefundTotal);
    }

    [Fact]
    public async Task Partial_authorisation_uses_authorised_amount_in_payment_events_and_summary()
    {
        var customerId = Medo.Uuid7.NewGuid();
        var merchantId = Medo.Uuid7.NewGuid();
        var repo = new InMemorySummaryPaymentRepository(merchantId, "Cafe del Sol");
        var customerRepo = new StubCustomerRepo(new Customer
        {
            CustomerId = customerId,
            Email = "alice@example.com",
            StoredCards = { new StoredCard { StoredCardId = Medo.Uuid7.NewGuid(), CustomerId = customerId, AcmeToken = "tok" } }
        });
        var merchantRepo = new StubMerchantRepo(new SubMerchant
        {
            SubMerchantId = merchantId,
            ZapperMerchantId = "ZAP001",
            TradingName = "Cafe del Sol",
            City = "Cape Town",
            Region = "WC",
            Country = "ZA",
            MerchantCategoryCode = "5812"
        });
        var acme = new PartialAuthAcme(authorisedAmount: 1500);
        var paymentService = new PaymentService(
            repo,
            customerRepo,
            merchantRepo,
            acme,
            new NoopUow(),
            Options.Create(new AcmePayOptions { MerchantId = "M1" }),
            NullLogger<PaymentService>.Instance);

        await paymentService.CreatePaymentAsync(new CreatePaymentRequestDto
        {
            CustomerId = customerId,
            SubMerchantId = merchantId,
            Amount = 2000,
            AppPaymentId = Guid.NewGuid().ToString()
        }, CancellationToken.None);

        var summaryService = new DailyPaymentSummaryService(repo);
        var summary = await summaryService.GetSummaryAsync(DateOnly.FromDateTime(DateTime.UtcNow), CancellationToken.None);

        var item = Assert.Single(summary.Items);
        Assert.Equal(1, item.ApprovedCount);
        Assert.Equal(1500, item.ApprovedTotal);
    }

    private sealed class StubSummaryRepository(IReadOnlyList<PaymentEventSummaryRow> rows) : IPaymentRepository
    {
        public DateTime LastFromUtc { get; private set; }
        public DateTime LastToUtc { get; private set; }

        public Task<IReadOnlyList<PaymentEventSummaryRow>> GetEventSummaryRowsAsync(
            DateTime fromUtcInclusive, DateTime toUtcExclusive, CancellationToken ct)
        {
            LastFromUtc = fromUtcInclusive;
            LastToUtc = toUtcExclusive;
            return Task.FromResult(rows);
        }

        public Task<Payment?> GetByAppPaymentIdAsync(Guid id, CancellationToken ct) => Task.FromResult<Payment?>(null);
        public Task<Payment?> GetByIdAsync(Guid id, CancellationToken ct) => Task.FromResult<Payment?>(null);
        public Task<Payment?> GetByAcmeTransactionIdAsync(Guid id, CancellationToken ct) => Task.FromResult<Payment?>(null);
        public Task<Payment?> GetByRetrievalReferenceNumberAsync(string rrn, CancellationToken ct) => Task.FromResult<Payment?>(null);
        public Task<IReadOnlyList<Payment>> GetStaleInFlightAsync(DateTime cutoff, int take, CancellationToken ct) => Task.FromResult<IReadOnlyList<Payment>>([]);
        public Task AddAsync(Payment payment, CancellationToken ct) => Task.CompletedTask;
        public Task AddPaymentEventAsync(PaymentEvent paymentEvent, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class InMemorySummaryPaymentRepository(Guid merchantId, string tradingName) : IPaymentRepository
    {
        private readonly List<Payment> _payments = [];
        private readonly List<PaymentEvent> _events = [];

        public Task<Payment?> GetByAppPaymentIdAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(_payments.FirstOrDefault(p => p.AppPaymentId == id));
        public Task<Payment?> GetByIdAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(_payments.FirstOrDefault(p => p.PaymentId == id));
        public Task<Payment?> GetByAcmeTransactionIdAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(_payments.FirstOrDefault(p => p.AcmeTransactionId == id));
        public Task<Payment?> GetByRetrievalReferenceNumberAsync(string rrn, CancellationToken ct) =>
            Task.FromResult(_payments.FirstOrDefault(p => p.RetrievalReferenceNumber == rrn));
        public Task<IReadOnlyList<Payment>> GetStaleInFlightAsync(DateTime cutoff, int take, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Payment>>([]);

        public Task AddAsync(Payment payment, CancellationToken ct)
        {
            _payments.Add(payment);
            return Task.CompletedTask;
        }

        public Task AddPaymentEventAsync(PaymentEvent paymentEvent, CancellationToken ct)
        {
            _events.Add(paymentEvent);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<PaymentEventSummaryRow>> GetEventSummaryRowsAsync(
            DateTime fromUtcInclusive, DateTime toUtcExclusive, CancellationToken ct)
        {
            IReadOnlyList<PaymentEventSummaryRow> result = _events
                .Where(e => e.EventDateTimeUtc >= fromUtcInclusive && e.EventDateTimeUtc < toUtcExclusive)
                .Select(e => new PaymentEventSummaryRow(
                    merchantId,
                    tradingName,
                    e.CurrencyCode,
                    e.EventType,
                    e.PreviousStatus,
                    e.NewStatus,
                    e.Amount))
                .ToList();
            return Task.FromResult(result);
        }
    }

    private sealed class PartialAuthAcme(long authorisedAmount) : IAcmePayService
    {
        public Task<AcmePaymentResponseDto> SubmitPaymentAsync(AcmePaymentRequestDto request, CancellationToken ct) =>
            Task.FromResult(new AcmePaymentResponseDto
            {
                PaymentResponse = new AcmePaymentResponseBodyDto
                {
                    TransactionID = request.PaymentRequest.TransactionID,
                    OrderNumber = request.PaymentRequest.OrderNumber,
                    ReconID = "MR1",
                    AuthCode = "123456",
                    AuthAmount = authorisedAmount,
                    TransactionStatus = "Success",
                    ResponseDetail = new AcmeResponseDetailDto { Source = "Acquirer", Code = "00", Description = "Partial approval" }
                }
            });

        public Task<AcmeRttqResponseDto?> QueryTransactionAsync(string transactionId, CancellationToken ct) =>
            Task.FromResult<AcmeRttqResponseDto?>(null);
    }

    private sealed class StubCustomerRepo(Customer customer) : ICustomerRepository
    {
        public Task<Customer?> GetByIdAsync(Guid id, CancellationToken ct) =>
            Task.FromResult<Customer?>(customer.CustomerId == id ? customer : null);
    }

    private sealed class StubMerchantRepo(SubMerchant merchant) : ISubMerchantRepository
    {
        public Task<SubMerchant?> GetByIdAsync(Guid id, CancellationToken ct) =>
            Task.FromResult<SubMerchant?>(merchant.SubMerchantId == id ? merchant : null);
    }

    private sealed class NoopUow : IUnitOfWork
    {
        public Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken ct) => operation();
        public void ClearTracking() { }
        public Task SaveChangesAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
