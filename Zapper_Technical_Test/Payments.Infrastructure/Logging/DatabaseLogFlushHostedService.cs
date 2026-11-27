using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;

namespace Zapper_Technical_Test.Payments.Infrastructure.Logging
{
    public sealed class DatabaseLogFlushHostedService : BackgroundService
    {
        private readonly DatabaseLogSink _sink;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IOptionsMonitor<DatabaseLoggingOptions> _options;

        public DatabaseLogFlushHostedService(
            DatabaseLogSink sink,
            IServiceScopeFactory scopeFactory,
            IOptionsMonitor<DatabaseLoggingOptions> options)
        {
            _sink = sink;
            _scopeFactory = scopeFactory;
            _options = options;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var batch = new List<ApplicationLog>();

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (!await _sink.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
                    {
                        break;
                    }

                    var options = _options.CurrentValue;
                    var batchSize = Math.Max(1, options.BatchSize);
                    var flushInterval = TimeSpan.FromMilliseconds(Math.Max(50, options.FlushIntervalMilliseconds));

                    // Small coalescing window so bursts commit in one round-trip.
                    try
                    {
                        await Task.Delay(flushInterval, stoppingToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }

                    DrainIntoBatch(batch, batchSize);
                    if (batch.Count > 0)
                    {
                        await PersistBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                        batch.Clear();
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[DatabaseLogFlush] Loop error: {ex.Message}");
                    batch.Clear();
                }
            }
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _sink.Complete();
            await base.StopAsync(cancellationToken).ConfigureAwait(false);

            // Flush any logs queued right up to shutdown (e.g. GracefulShutdownHostedService logs).
            using var flushCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var batchSize = Math.Max(1, _options.CurrentValue.BatchSize);
            var batch = new List<ApplicationLog>(batchSize);

            while (true)
            {
                DrainIntoBatch(batch, batchSize);
                if (batch.Count == 0)
                {
                    break;
                }

                await PersistBatchAsync(batch, flushCts.Token).ConfigureAwait(false);
                batch.Clear();
            }
        }

        private void DrainIntoBatch(List<ApplicationLog> batch, int maxCount)
        {
            while (batch.Count < maxCount && _sink.Reader.TryRead(out var item))
            {
                batch.Add(item);
            }
        }

        private async Task PersistBatchAsync(List<ApplicationLog> batch, CancellationToken cancellationToken)
        {
            using var _ = DatabaseLogSink.SuppressCurrentAsyncFlow();
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();
                await db.ApplicationLogs.AddRangeAsync(batch, cancellationToken).ConfigureAwait(false);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[DatabaseLogFlush] Failed to persist {batch.Count} log(s): {ex.Message}");
            }
        }
    }
}
