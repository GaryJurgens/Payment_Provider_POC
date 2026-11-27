using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Net;
using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;

namespace Payments.Tests;

public class CircuitBreakerTests
{
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private static (AcmeCircuitBreaker Breaker, ManualTime Time) Create(int threshold = 3, int breakSeconds = 30)
    {
        var time = new ManualTime();
        var breaker = new AcmeCircuitBreaker(
            Options.Create(new AcmePayOptions
            {
                CircuitBreakerFailureThreshold = threshold,
                CircuitBreakerBreakSeconds = breakSeconds
            }),
            time,
            NullLogger<AcmeCircuitBreaker>.Instance);
        return (breaker, time);
    }

    [Fact]
    public void Opens_after_the_failure_threshold_and_fails_fast()
    {
        var (breaker, _) = Create(threshold: 3);

        for (var i = 0; i < 3; i++)
        {
            Assert.True(breaker.TryAcquire(out _));
            breaker.RecordFailure();
        }

        Assert.Equal(CircuitState.Open, breaker.State);
        Assert.False(breaker.TryAcquire(out var retryIn));
        Assert.True(retryIn > TimeSpan.Zero);
    }

    [Fact]
    public void A_success_resets_the_consecutive_failure_count()
    {
        var (breaker, _) = Create(threshold: 3);

        breaker.RecordFailure();
        breaker.RecordFailure();
        breaker.RecordSuccess();
        breaker.RecordFailure();
        breaker.RecordFailure();

        Assert.Equal(CircuitState.Closed, breaker.State);
    }

    [Fact]
    public void After_the_break_one_probe_is_allowed_and_success_closes_the_circuit()
    {
        var (breaker, time) = Create(threshold: 1, breakSeconds: 30);
        breaker.RecordFailure();
        Assert.False(breaker.TryAcquire(out _));

        time.Advance(TimeSpan.FromSeconds(31));

        Assert.True(breaker.TryAcquire(out _));      // the probe
        Assert.False(breaker.TryAcquire(out _));     // everyone else still fails fast
        Assert.Equal(CircuitState.HalfOpen, breaker.State);

        breaker.RecordSuccess();
        Assert.Equal(CircuitState.Closed, breaker.State);
        Assert.True(breaker.TryAcquire(out _));
    }

    [Fact]
    public void A_failed_probe_reopens_the_circuit()
    {
        var (breaker, time) = Create(threshold: 1, breakSeconds: 30);
        breaker.RecordFailure();
        time.Advance(TimeSpan.FromSeconds(31));

        Assert.True(breaker.TryAcquire(out _));
        breaker.RecordFailure();

        Assert.Equal(CircuitState.Open, breaker.State);
        Assert.False(breaker.TryAcquire(out _));
    }

    private sealed class ThrowingAcme(Func<Exception> ex) : Zapper_Technical_Test.Payments.Application.Interfaces.IAcmePayService
    {
        public int Calls;
        public Task<AcmePaymentResponseDto> SubmitPaymentAsync(AcmePaymentRequestDto r, CancellationToken ct)
        {
            Calls++;
            throw ex();
        }

        public Task<AcmeRttqResponseDto?> QueryTransactionAsync(string id, CancellationToken ct)
        {
            Calls++;
            throw ex();
        }
    }

    [Fact]
    public async Task Decorator_stops_calling_acme_once_open_for_timeouts_and_5xx()
    {
        var (breaker, _) = Create(threshold: 2);
        var inner = new ThrowingAcme(() => new AcmeTimeoutException("t"));
        var service = new CircuitBreakingAcmePayService(inner, breaker);

        await Assert.ThrowsAsync<AcmeTimeoutException>(() => service.SubmitPaymentAsync(new(), default));
        await Assert.ThrowsAsync<AcmeTimeoutException>(() => service.SubmitPaymentAsync(new(), default));
        await Assert.ThrowsAsync<AcmeCircuitOpenException>(() => service.SubmitPaymentAsync(new(), default));
        await Assert.ThrowsAsync<AcmeCircuitOpenException>(() => service.QueryTransactionAsync("x", default));

        Assert.Equal(2, inner.Calls); // the open circuit never reached Acme
    }

    [Fact]
    public async Task Client_errors_do_not_trip_the_breaker()
    {
        var (breaker, _) = Create(threshold: 2);
        var inner = new ThrowingAcme(() => new AcmeApiException("bad", HttpStatusCode.BadRequest, ""));
        var service = new CircuitBreakingAcmePayService(inner, breaker);

        for (var i = 0; i < 5; i++)
        {
            await Assert.ThrowsAsync<AcmeApiException>(() => service.SubmitPaymentAsync(new(), default));
        }

        Assert.Equal(CircuitState.Closed, breaker.State);
    }
}
