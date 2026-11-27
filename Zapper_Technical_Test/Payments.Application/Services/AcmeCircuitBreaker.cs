using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    public enum CircuitState
    {
        Closed,
        Open,
        HalfOpen
    }

    /// <summary>
    /// Process-wide circuit breaker for Acme. After N consecutive failures (timeouts,
    /// transport errors, 5xx) it opens and calls fail fast for the break duration, so a
    /// degraded Acme cannot exhaust our threads/connections. After the break a single
    /// probe call is let through (half-open): success closes the circuit, failure re-opens it.
    /// </summary>
    public sealed class AcmeCircuitBreaker
    {
        private readonly object _gate = new();
        private readonly int _failureThreshold;
        private readonly TimeSpan _breakDuration;
        private readonly TimeProvider _time;
        private readonly ILogger<AcmeCircuitBreaker> _logger;

        private CircuitState _state = CircuitState.Closed;
        private int _failures;
        private DateTimeOffset _openedAt;
        private bool _probeInFlight;

        public AcmeCircuitBreaker(
            IOptions<AcmePayOptions> options,
            TimeProvider time,
            ILogger<AcmeCircuitBreaker> logger)
        {
            var o = options.Value;
            _failureThreshold = Math.Max(1, o.CircuitBreakerFailureThreshold);
            _breakDuration = TimeSpan.FromSeconds(Math.Max(1, o.CircuitBreakerBreakSeconds));
            _time = time;
            _logger = logger;
        }

        public CircuitState State
        {
            get { lock (_gate) { return _state; } }
        }

        /// <summary>True if a call may proceed; otherwise <paramref name="retryIn"/> says how long to wait.</summary>
        public bool TryAcquire(out TimeSpan retryIn)
        {
            lock (_gate)
            {
                retryIn = TimeSpan.Zero;

                switch (_state)
                {
                    case CircuitState.Closed:
                        return true;

                    case CircuitState.Open:
                        var elapsed = _time.GetUtcNow() - _openedAt;
                        if (elapsed < _breakDuration)
                        {
                            retryIn = _breakDuration - elapsed;
                            return false;
                        }

                        _state = CircuitState.HalfOpen;
                        _probeInFlight = true;
                        _logger.LogWarning("Acme circuit half-open: sending a probe request");
                        return true;

                    default: // HalfOpen
                        if (_probeInFlight)
                        {
                            retryIn = TimeSpan.FromSeconds(1);
                            return false;
                        }

                        _probeInFlight = true;
                        return true;
                }
            }
        }

        public void RecordSuccess()
        {
            lock (_gate)
            {
                if (_state != CircuitState.Closed)
                {
                    _logger.LogWarning("Acme circuit closed: Acme is responding again");
                }

                _state = CircuitState.Closed;
                _failures = 0;
                _probeInFlight = false;
            }
        }

        public void RecordFailure()
        {
            lock (_gate)
            {
                _probeInFlight = false;

                if (_state == CircuitState.HalfOpen)
                {
                    Open("probe request failed");
                    return;
                }

                _failures++;
                if (_state == CircuitState.Closed && _failures >= _failureThreshold)
                {
                    Open($"{_failures} consecutive failures");
                }
            }
        }

        /// <summary>The call ended without a verdict (e.g. caller cancelled): free the probe slot.</summary>
        public void Release()
        {
            lock (_gate)
            {
                if (_state == CircuitState.HalfOpen)
                {
                    _probeInFlight = false;
                }
            }
        }

        private void Open(string reason)
        {
            _state = CircuitState.Open;
            _openedAt = _time.GetUtcNow();
            _logger.LogError(
                "Acme circuit OPEN ({Reason}); failing fast for {Seconds}s",
                reason, _breakDuration.TotalSeconds);
        }
    }
}
