using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Api;
using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Hosting;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Payments.Tests;

public class GracefulShutdownTests
{
    [Fact]
    public async Task Soft_shutdown_waits_for_in_flight_requests_to_finish_then_completes()
    {
        var tracker = new InFlightRequestTracker();
        Assert.True(tracker.TryBeginRequest("POST", "/api/payments", out var requestId));
        Assert.Equal(1, tracker.ActiveCount);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var drainTask = tracker.WaitForDrainAsync(cts.Token);

        Assert.True(tracker.IsShuttingDown);
        Assert.False(drainTask.IsCompleted);

        // New requests are rejected once shutdown has started.
        Assert.False(tracker.TryBeginRequest("POST", "/api/payments", out _, rejectIfShuttingDown: true));

        // Complete the active in-flight request.
        tracker.EndRequest(requestId);
        var drained = await drainTask;

        Assert.True(drained);
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public async Task Hard_shutdown_timeout_returns_false_and_reports_remaining_requests()
    {
        var tracker = new InFlightRequestTracker();
        Assert.True(tracker.TryBeginRequest("POST", "/api/payments", out _));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var drained = await tracker.WaitForDrainAsync(cts.Token);

        Assert.False(drained);
        var remaining = tracker.GetSnapshot();
        var active = Assert.Single(remaining);
        Assert.Equal("POST", active.Method);
        Assert.Equal("/api/payments", active.Path);
    }

    [Fact]
    public async Task Middleware_rejects_new_business_requests_with_503_but_allows_health_probes()
    {
        var tracker = new InFlightRequestTracker();
        tracker.BeginShutdown();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(tracker);
        services.Configure<ShutdownOptions>(o =>
        {
            o.RejectNewRequestsDuringShutdown = true;
            o.RetryAfterSeconds = 7;
        });
        await using var sp = services.BuildServiceProvider();

        var appBuilder = new ApplicationBuilder(sp);
        appBuilder.UseGracefulShutdown();
        var nextCalled = false;
        appBuilder.Run(ctx =>
        {
            nextCalled = true;
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });
        var pipeline = appBuilder.Build();

        // 1. Business endpoint -> 503 with Retry-After and Connection: close
        var paymentCtx = new DefaultHttpContext
        {
            RequestServices = sp,
            Request = { Method = "POST", Path = "/api/payments" },
            Response = { Body = new MemoryStream() }
        };
        await pipeline(paymentCtx);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, paymentCtx.Response.StatusCode);
        Assert.Equal("7", paymentCtx.Response.Headers.RetryAfter.ToString());
        Assert.Equal("close", paymentCtx.Response.Headers.Connection.ToString());

        // 2. Health endpoint -> passes through middleware even during shutdown
        var healthCtx = new DefaultHttpContext
        {
            RequestServices = sp,
            Request = { Method = "GET", Path = "/health" },
            Response = { Body = new MemoryStream() }
        };
        await pipeline(healthCtx);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, healthCtx.Response.StatusCode);
    }

    [Fact]
    public async Task Hosted_service_marks_tracker_on_application_stopping_and_drains_in_flight()
    {
        var tracker = new InFlightRequestTracker();
        var lifetime = new TestHostLifetime();
        var options = new TestOptionsMonitor<ShutdownOptions>(new ShutdownOptions
        {
            DrainGraceSeconds = 0,
            RejectNewRequestsDuringShutdown = true
        });
        var hosted = new GracefulShutdownHostedService(
            tracker, lifetime, options, NullLogger<GracefulShutdownHostedService>.Instance);

        await hosted.StartAsync(CancellationToken.None);

        Assert.True(tracker.TryBeginRequest("POST", "/api/payments", out var id));
        lifetime.TriggerStopping();
        Assert.True(tracker.IsShuttingDown);

        var stopTask = hosted.StopAsync(new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);
        Assert.False(stopTask.IsCompleted);

        tracker.EndRequest(id);
        await stopTask;
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public async Task Payment_service_persists_unknown_when_cancelled_mid_acme_call()
    {
        var customerId = Medo.Uuid7.NewGuid();
        var merchantId = Medo.Uuid7.NewGuid();
        var paymentRepo = new InMemoryPaymentRepository();
        var customerRepo = new StubCustomerRepository(new Customer
        {
            CustomerId = customerId,
            Email = "alice@example.com",
            StoredCards = { new StoredCard { StoredCardId = Medo.Uuid7.NewGuid(), CustomerId = customerId, AcmeToken = "tok_123" } }
        });
        var merchantRepo = new StubSubMerchantRepository(new SubMerchant
        {
            SubMerchantId = merchantId,
            ZapperMerchantId = "ZAP0001",
            TradingName = "Cafe",
            City = "Cape Town",
            Region = "WC",
            Country = "ZA",
            MerchantCategoryCode = "5812"
        });
        var uow = new RecordingUnitOfWork();

        using var callerCts = new CancellationTokenSource();
        var acme = new CancellingAcmeService(callerCts);

        var service = new PaymentService(
            paymentRepo,
            customerRepo,
            merchantRepo,
            acme,
            uow,
            Options.Create(new AcmePayOptions { MerchantId = "8B67BF88-BB8D-4EB5-ADFC-0F5C97C7ED67" }),
            NullLogger<PaymentService>.Instance);

        var result = await service.CreatePaymentAsync(new CreatePaymentRequestDto
        {
            CustomerId = customerId,
            SubMerchantId = merchantId,
            Amount = 1500,
            AppPaymentId = Guid.NewGuid().ToString()
        }, callerCts.Token);

        Assert.Equal("Unknown", result.Status);
        var saved = Assert.Single(paymentRepo.Payments);
        Assert.Equal(PaymentStatus.Unknown, saved.Status);
        Assert.Contains(paymentRepo.Events, e => e.EventType == PaymentEventTypes.AcmeTimeout);
        Assert.True(uow.LastSaveHadUncancelledToken);
    }

    private sealed class CancellingAcmeService(CancellationTokenSource cts) : IAcmePayService
    {
        public Task<AcmePaymentResponseDto> SubmitPaymentAsync(AcmePaymentRequestDto request, CancellationToken cancellationToken)
        {
            cts.Cancel();
            return Task.FromCanceled<AcmePaymentResponseDto>(cancellationToken);
        }

        public Task<AcmeRttqResponseDto?> QueryTransactionAsync(string transactionId, CancellationToken cancellationToken) =>
            Task.FromResult<AcmeRttqResponseDto?>(null);
    }

    private sealed class InMemoryPaymentRepository : IPaymentRepository
    {
        public List<Payment> Payments { get; } = [];
        public List<PaymentEvent> Events { get; } = [];

        public Task<Payment?> GetByAppPaymentIdAsync(Guid appPaymentId, CancellationToken ct) =>
            Task.FromResult(Payments.FirstOrDefault(p => p.AppPaymentId == appPaymentId));

        public Task<Payment?> GetByIdAsync(Guid paymentId, CancellationToken ct) =>
            Task.FromResult(Payments.FirstOrDefault(p => p.PaymentId == paymentId));

        public Task<Payment?> GetByAcmeTransactionIdAsync(Guid acmeTransactionId, CancellationToken ct) =>
            Task.FromResult(Payments.FirstOrDefault(p => p.AcmeTransactionId == acmeTransactionId));

        public Task<Payment?> GetByRetrievalReferenceNumberAsync(string rrn, CancellationToken ct) =>
            Task.FromResult(Payments.FirstOrDefault(p => p.RetrievalReferenceNumber == rrn));

        public Task<IReadOnlyList<Payment>> GetStaleInFlightAsync(DateTime updatedBeforeUtc, int take, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Payment>>([]);

        public Task AddAsync(Payment payment, CancellationToken ct)
        {
            Payments.Add(payment);
            return Task.CompletedTask;
        }

        public Task AddPaymentEventAsync(PaymentEvent paymentEvent, CancellationToken ct)
        {
            Events.Add(paymentEvent);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<PaymentEventSummaryRow>> GetEventSummaryRowsAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PaymentEventSummaryRow>>([]);
    }

    private sealed class StubCustomerRepository(Customer customer) : ICustomerRepository
    {
        public Task<Customer?> GetByIdAsync(Guid customerId, CancellationToken ct) =>
            Task.FromResult<Customer?>(customer.CustomerId == customerId ? customer : null);
    }

    private sealed class StubSubMerchantRepository(SubMerchant merchant) : ISubMerchantRepository
    {
        public Task<SubMerchant?> GetByIdAsync(Guid subMerchantId, CancellationToken ct) =>
            Task.FromResult<SubMerchant?>(merchant.SubMerchantId == subMerchantId ? merchant : null);
    }

    private sealed class RecordingUnitOfWork : IUnitOfWork
    {
        public bool LastSaveHadUncancelledToken { get; private set; }

        public Task ExecuteInTransactionAsync(Func<Task> operation, CancellationToken ct) => operation();
        public void ClearTracking() { }

        public Task SaveChangesAsync(CancellationToken ct)
        {
            LastSaveHadUncancelledToken = !ct.IsCancellationRequested;
            return Task.CompletedTask;
        }
    }

    private sealed class TestHostLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource _stopping = new();
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => _stopping.Cancel();
        public void TriggerStopping() => _stopping.Cancel();
    }

    private sealed class TestOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;
        public T Get(string? name) => currentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
