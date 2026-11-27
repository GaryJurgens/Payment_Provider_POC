using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    /// <summary>
    /// Periodically resolves payments stuck in Pending/Processing/Unknown. Safe to run on
    /// every instance: updates are guarded by the payment's optimistic concurrency token.
    /// Stops promptly on shutdown (the current payment finishes, then the loop exits).
    /// </summary>
    public sealed class StalePaymentReconciler : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ReconciliationOptions _options;
        private readonly ILogger<StalePaymentReconciler> _logger;

        public StalePaymentReconciler(
            IServiceScopeFactory scopeFactory,
            IOptions<ReconciliationOptions> options,
            ILogger<StalePaymentReconciler> logger)
        {
            _scopeFactory = scopeFactory;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Enabled)
            {
                _logger.LogInformation("Stale payment reconciler is disabled");
                return;
            }

            var interval = TimeSpan.FromSeconds(Math.Max(5, _options.IntervalSeconds));
            _logger.LogInformation(
                "Stale payment reconciler started (every {Interval}s, stale after {Stale}s)",
                interval.TotalSeconds, _options.StaleAfterSeconds);

            using var timer = new PeriodicTimer(interval);
            try
            {
                do
                {
                    try
                    {
                        // A fresh scope (and DbContext) per pass.
                        await using var scope = _scopeFactory.CreateAsyncScope();
                        var service = scope.ServiceProvider
                            .GetRequiredService<IPaymentReconciliationService>();
                        await service.ReconcileStaleAsync(stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // Never let one bad pass kill the loop.
                        _logger.LogError(ex, "Stale payment reconciliation pass failed");
                    }
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException)
            {
                // shutting down
            }

            _logger.LogInformation("Stale payment reconciler stopped");
        }
    }
}
