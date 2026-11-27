using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Text.Json;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Infrastructure.Logging
{
    public sealed class DatabaseLoggerProvider : ILoggerProvider, ISupportExternalScope
    {
        private readonly DatabaseLogSink _sink;
        private readonly IOptionsMonitor<DatabaseLoggingOptions> _options;
        private IExternalScopeProvider _scopeProvider = new LoggerExternalScopeProvider();

        public DatabaseLoggerProvider(
            DatabaseLogSink sink,
            IOptionsMonitor<DatabaseLoggingOptions> options)
        {
            _sink = sink;
            _options = options;
        }

        public ILogger CreateLogger(string categoryName) =>
            new DatabaseLogger(categoryName, _sink, _options, () => _scopeProvider);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) =>
            _scopeProvider = scopeProvider ?? new LoggerExternalScopeProvider();

        public void Dispose()
        {
        }

        internal static bool ShouldCapture(string categoryName, LogLevel logLevel, DatabaseLoggingOptions options)
        {
            if (!options.Enabled || DatabaseLogSink.IsSuppressed || logLevel == LogLevel.None || logLevel < options.MinimumLevel)
            {
                return false;
            }

            if (logLevel >= LogLevel.Warning)
            {
                return true;
            }

            // Skip verbose EF Core / Npgsql / HttpClient / ASP.NET framework info logs;
            // keep application logs, request logs, shutdown logs, and host lifecycle events.
            return categoryName.StartsWith("Zapper_Technical_Test", StringComparison.Ordinal)
                || string.Equals(categoryName, "RequestLog", StringComparison.Ordinal)
                || string.Equals(categoryName, "GracefulShutdown", StringComparison.Ordinal)
                || string.Equals(categoryName, "Program", StringComparison.Ordinal)
                || categoryName.StartsWith("Microsoft.Hosting.Lifetime", StringComparison.Ordinal);
        }

        private sealed class DatabaseLogger(
            string categoryName,
            DatabaseLogSink sink,
            IOptionsMonitor<DatabaseLoggingOptions> optionsMonitor,
            Func<IExternalScopeProvider> getScopeProvider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull =>
                getScopeProvider().Push(state);

            public bool IsEnabled(LogLevel logLevel) =>
                ShouldCapture(categoryName, logLevel, optionsMonitor.CurrentValue);

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel))
                {
                    return;
                }

                var message = formatter(state, exception);
                if (string.IsNullOrWhiteSpace(message) && exception is null)
                {
                    return;
                }

                var props = new Dictionary<string, object?>(StringComparer.Ordinal);
                Guid? paymentId = AcmeAuditScope.CurrentPaymentId;
                string? requestMethod = null;
                string? requestPath = null;
                string? traceId = Activity.Current?.TraceId.ToString();

                CollectProperties(state, props, ref paymentId, ref requestMethod, ref requestPath, ref traceId);

                getScopeProvider().ForEachScope((scope, acc) =>
                {
                    if (scope is IEnumerable<KeyValuePair<string, object?>> scopeValues)
                    {
                        CollectProperties(scopeValues, acc, ref paymentId, ref requestMethod, ref requestPath, ref traceId);
                    }
                }, props);

                var entry = new ApplicationLog
                {
                    TimestampUtc = DateTime.UtcNow,
                    Level = Truncate(logLevel.ToString(), 20),
                    Category = Truncate(categoryName, 200),
                    EventId = eventId.Id,
                    Message = message ?? string.Empty,
                    Exception = exception?.ToString(),
                    TraceId = TruncateNullable(traceId, 64),
                    RequestMethod = TruncateNullable(requestMethod, 16),
                    RequestPath = TruncateNullable(requestPath, 300),
                    PaymentId = paymentId,
                    PropertiesJson = props.Count > 0 ? JsonSerializer.Serialize(props) : null
                };

                sink.TryEnqueue(entry);
            }

            private static void CollectProperties<TState>(
                TState state,
                Dictionary<string, object?> props,
                ref Guid? paymentId,
                ref string? requestMethod,
                ref string? requestPath,
                ref string? traceId)
            {
                if (state is not IEnumerable<KeyValuePair<string, object?>> kvs)
                {
                    return;
                }

                foreach (var (key, rawValue) in kvs)
                {
                    if (string.IsNullOrWhiteSpace(key) || string.Equals(key, "{OriginalFormat}", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var value = IsSensitiveKey(key) ? "[REDACTED]" : NormalizeValue(rawValue);
                    props[key] = value;

                    if (paymentId is null && string.Equals(key, "PaymentId", StringComparison.OrdinalIgnoreCase))
                    {
                        if (rawValue is Guid g && g != Guid.Empty)
                        {
                            paymentId = g;
                        }
                        else if (rawValue is string s && Guid.TryParse(s, out var parsed) && parsed != Guid.Empty)
                        {
                            paymentId = parsed;
                        }
                    }
                    else if (requestMethod is null &&
                             (string.Equals(key, "Method", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(key, "RequestMethod", StringComparison.OrdinalIgnoreCase)))
                    {
                        requestMethod = rawValue?.ToString();
                    }
                    else if (requestPath is null &&
                             (string.Equals(key, "Path", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(key, "RequestPath", StringComparison.OrdinalIgnoreCase)))
                    {
                        requestPath = rawValue?.ToString();
                    }
                    else if (traceId is null && string.Equals(key, "TraceId", StringComparison.OrdinalIgnoreCase))
                    {
                        traceId = rawValue?.ToString();
                    }
                }
            }

            private static bool IsSensitiveKey(string key) =>
                key.Contains("password", StringComparison.OrdinalIgnoreCase)
                || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
                || key.Contains("apikey", StringComparison.OrdinalIgnoreCase)
                || key.Contains("token", StringComparison.OrdinalIgnoreCase)
                || key.Contains("authorization", StringComparison.OrdinalIgnoreCase)
                || key.Contains("connectionstring", StringComparison.OrdinalIgnoreCase);

            private static object? NormalizeValue(object? value) =>
                value switch
                {
                    null => null,
                    string or bool or int or long or double or decimal or Guid or DateTime or DateTimeOffset => value,
                    _ => value.ToString()
                };

            private static string Truncate(string value, int maxLength) =>
                value.Length <= maxLength ? value : value[..maxLength];

            private static string? TruncateNullable(string? value, int maxLength) =>
                string.IsNullOrEmpty(value) ? null : Truncate(value, maxLength);
        }
    }
}
