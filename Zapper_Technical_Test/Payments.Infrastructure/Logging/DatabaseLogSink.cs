using Microsoft.Extensions.Options;
using System.Threading.Channels;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Infrastructure.Logging
{
    public sealed class DatabaseLogSink
    {
        private static readonly AsyncLocal<bool> Suppressed = new();

        private readonly Channel<ApplicationLog> _channel;

        public DatabaseLogSink(IOptions<DatabaseLoggingOptions> options)
        {
            var capacity = Math.Max(100, options.Value.QueueCapacity);
            _channel = Channel.CreateBounded<ApplicationLog>(new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });
        }

        public static bool IsSuppressed => Suppressed.Value;

        public static IDisposable SuppressCurrentAsyncFlow()
        {
            var previous = Suppressed.Value;
            Suppressed.Value = true;
            return new SuppressionScope(previous);
        }

        public bool TryEnqueue(ApplicationLog log) => _channel.Writer.TryWrite(log);

        public void Complete() => _channel.Writer.TryComplete();

        public ChannelReader<ApplicationLog> Reader => _channel.Reader;

        private sealed class SuppressionScope(bool previous) : IDisposable
        {
            public void Dispose() => Suppressed.Value = previous;
        }
    }
}
