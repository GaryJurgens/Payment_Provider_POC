using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Threading.RateLimiting;

namespace Zapper_Technical_Test.Payments.Infrastructure.AcmePay
{
    /// <summary>
    /// Keeps outbound calls under Acme's 20 req/s limit (token bucket, queued rather than
    /// failed) and retries HTTP 429 after the Retry-After delay. Retrying is safe because
    /// the request keeps the same TransactionID, which Acme replays.
    /// </summary>
    public sealed class AcmeRateLimitingHandler : DelegatingHandler
    {
        private readonly RateLimiter _limiter;
        private readonly AcmePayOptions _options;
        private readonly ILogger<AcmeRateLimitingHandler> _logger;

        public AcmeRateLimitingHandler(
            AcmeRateLimiter limiter,
            IOptions<AcmePayOptions> options,
            ILogger<AcmeRateLimitingHandler> logger)
        {
            _limiter = limiter.Limiter;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            // Buffer the body so the request can be re-sent.
            byte[]? body = request.Content is null
                ? null
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);

            for (var attempt = 0; ; attempt++)
            {
                using var lease = await _limiter.AcquireAsync(1, cancellationToken);
                if (!lease.IsAcquired)
                {
                    _logger.LogWarning(
                        "Acme rate-limit queue is full; rejecting {Method} {Uri}",
                        request.Method, request.RequestUri);
                    throw new HttpRequestException("Acme rate-limit queue is full.");
                }

                using var attemptRequest = Clone(request, body);
                var response = await base.SendAsync(attemptRequest, cancellationToken);

                if (response.StatusCode != HttpStatusCode.TooManyRequests ||
                    attempt >= _options.Max429Retries)
                {
                    return response;
                }

                var delay = RetryAfter(response);
                _logger.LogWarning(
                    "Acme returned 429 for {Method} {Uri}; waiting {DelaySeconds:F1}s (retry {Attempt}/{Max})",
                    request.Method, request.RequestUri, delay.TotalSeconds, attempt + 1, _options.Max429Retries);

                response.Dispose();
                await Task.Delay(delay, cancellationToken);
            }
        }

        private TimeSpan RetryAfter(HttpResponseMessage response)
        {
            var max = TimeSpan.FromSeconds(Math.Max(1, _options.MaxRetryAfterSeconds));
            var header = response.Headers.RetryAfter;

            TimeSpan wait = TimeSpan.FromSeconds(1);
            if (header?.Delta is { } delta)
            {
                wait = delta;
            }
            else if (header?.Date is { } date)
            {
                wait = date - DateTimeOffset.UtcNow;
            }
            else if (response.Headers.TryGetValues("Retry-After", out var values) &&
                     double.TryParse(values.FirstOrDefault(), NumberStyles.Float,
                         CultureInfo.InvariantCulture, out var seconds))
            {
                wait = TimeSpan.FromSeconds(seconds);
            }

            if (wait < TimeSpan.FromMilliseconds(100)) wait = TimeSpan.FromMilliseconds(100);
            return wait > max ? max : wait;
        }

        private static HttpRequestMessage Clone(HttpRequestMessage original, byte[]? body)
        {
            var clone = new HttpRequestMessage(original.Method, original.RequestUri)
            {
                Version = original.Version
            };

            foreach (var header in original.Headers)
            {
                clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            if (body is not null)
            {
                clone.Content = new ByteArrayContent(body);
                foreach (var header in original.Content!.Headers)
                {
                    clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            return clone;
        }
    }

    /// <summary>Singleton holder so all requests in this process share one bucket.</summary>
    public sealed class AcmeRateLimiter : IDisposable
    {
        public RateLimiter Limiter { get; }

        public AcmeRateLimiter(IOptions<AcmePayOptions> options)
        {
            var o = options.Value;
            var perSecond = Math.Max(1, o.MaxRequestsPerSecond);

            Limiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
            {
                TokenLimit = perSecond,
                TokensPerPeriod = perSecond,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = Math.Max(0, o.RateLimitQueueLimit),
                AutoReplenishment = true
            });
        }

        public void Dispose() => Limiter.Dispose();
    }
}
