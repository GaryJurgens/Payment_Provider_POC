using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;

namespace Payments.Tests;

public class AcmeCircuitBreakerTests
{
    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow += delta;
    }

    private static AcmeCircuitBreaker CreateBreaker(FakeTimeProvider time, int threshold = 3, int breakSeconds = 30)
    {
        var options = Options.Create(new AcmePayOptions
        {
            CircuitBreakerFailureThreshold = threshold,
            CircuitBreakerBreakSeconds = breakSeconds
        });
        return new AcmeCircuitBreaker(options, time, NullLogger<AcmeCircuitBreaker>.Instance);
    }

    [Fact]
    public void OpensAfterThresholdFailures_AndClosesAfterHalfOpenProbeSucceeds()
    {
        var time = new FakeTimeProvider();
        var breaker = CreateBreaker(time, threshold: 3, breakSeconds: 30);

        Assert.Equal(CircuitState.Closed, breaker.State);
        Assert.True(breaker.TryAcquire(out _));

        breaker.RecordFailure();
        breaker.RecordFailure();
        Assert.Equal(CircuitState.Closed, breaker.State);

        breaker.RecordFailure();
        Assert.Equal(CircuitState.Open, breaker.State);

        // Fast-fail while open
        Assert.False(breaker.TryAcquire(out var retryIn));
        Assert.True(retryIn > TimeSpan.Zero);

        // Advance past break duration -> HalfOpen, allows single probe
        time.Advance(TimeSpan.FromSeconds(31));
        Assert.True(breaker.TryAcquire(out _));
        Assert.Equal(CircuitState.HalfOpen, breaker.State);

        // Concurrent second call while probe is in flight is rejected
        Assert.False(breaker.TryAcquire(out _));

        // Probe succeeds -> Closed
        breaker.RecordSuccess();
        Assert.Equal(CircuitState.Closed, breaker.State);
        Assert.True(breaker.TryAcquire(out _));
    }

    [Fact]
    public void HalfOpenProbeFailure_ReOpensCircuit()
    {
        var time = new FakeTimeProvider();
        var breaker = CreateBreaker(time, threshold: 1, breakSeconds: 10);

        breaker.RecordFailure();
        Assert.Equal(CircuitState.Open, breaker.State);

        time.Advance(TimeSpan.FromSeconds(11));
        Assert.True(breaker.TryAcquire(out _));
        Assert.Equal(CircuitState.HalfOpen, breaker.State);

        breaker.RecordFailure();
        Assert.Equal(CircuitState.Open, breaker.State);
    }
}
