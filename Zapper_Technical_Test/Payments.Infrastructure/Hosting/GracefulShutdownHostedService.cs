using Microsoft.Extensions.Options;

namespace Zapper_Technical_Test.Payments.Infrastructure.Hosting
{
    /// <summary>
    /// Coordinates soft shutdown draining (and logs any remaining in-flight requests if the
    /// shutdown timeout expires and forces a hard stop). Registered after Kestrel so StopAsync
    /// drains active HTTP requests before Kestrel tears down connections.
    /// </summary>
    public sealed class GracefulShutdownHostedService : IHostedService
    {
        private readonly InFlightRequestTracker _tracker;
        private readonly IHostApplicationLifetime _lifetime;
        private readonly IOptionsMonitor<ShutdownOptions> _options;
        private readonly ILogger<GracefulShutdownHostedService> _logger;
        private CancellationTokenRegistration _stoppingRegistration;

        public GracefulShutdownHostedService(
            InFlightRequestTracker tracker,
            IHostApplicationLifetime lifetime,
            IOptionsMonitor<ShutdownOptions> options,
            ILogger<GracefulShutdownHostedService> logger)
        {
            _tracker = tracker;
            _lifetime = lifetime;
            _options = options;
            _logger = logger;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _stoppingRegistration = _lifetime.ApplicationStopping.Register(() =>
            {
                _tracker.BeginShutdown();
                _logger.LogWarning(
                    "Shutdown signal received; marking readiness unhealthy with {ActiveCount} in-flight request(s)",
                    _tracker.ActiveCount);
            });

            return Task.CompletedTask;
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            _tracker.BeginShutdown();
            var options = _options.CurrentValue;

            if (options.DrainGraceSeconds > 0)
            {
                _logger.LogInformation(
                    "Waiting {GraceSeconds}s pre-drain grace period for load balancer deregistration",
                    options.DrainGraceSeconds);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(options.DrainGraceSeconds), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Host shutdown timeout expired during grace period.
                }
            }

            var activeAtDrainStart = _tracker.ActiveCount;
            if (activeAtDrainStart > 0)
            {
                _logger.LogInformation(
                    "Draining {ActiveCount} in-flight request(s) before stopping HTTP server",
                    activeAtDrainStart);
            }

            var drained = await _tracker.WaitForDrainAsync(cancellationToken).ConfigureAwait(false);
            if (drained)
            {
                _logger.LogInformation("Graceful shutdown completed cleanly; all in-flight requests finished");
            }
            else
            {
                var remaining = _tracker.GetSnapshot();
                var details = string.Join(", ",
                    remaining.Select(r => $"{r.Method} {r.Path} ({r.Elapsed.TotalMilliseconds:F0}ms)"));

                _logger.LogCritical(
                    "Shutdown timeout reached with {RemainingCount} in-flight request(s) still running [{Requests}]; forcing shutdown. In-flight payments remain persisted as Pending/Unknown for RTTQ reconciliation.",
                    remaining.Count, details);
            }

            await _stoppingRegistration.DisposeAsync().ConfigureAwait(false);
        }
    }
}
