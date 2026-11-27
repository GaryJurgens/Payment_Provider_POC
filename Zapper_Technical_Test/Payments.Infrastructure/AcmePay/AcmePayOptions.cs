namespace Zapper_Technical_Test.Payments.Infrastructure.AcmePay
{
    public sealed class AcmePayOptions
    {
        public const string SectionName = "Acme";

        public string BaseUrl { get; set; } = string.Empty;

        public string MerchantId { get; set; } = string.Empty;

        /// <summary>Bearer token for the Acme API.</summary>
        public string ApiKey { get; set; } = string.Empty;

        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>Acme allows 20 req/s per account; stay just under it (per instance).</summary>
        public int MaxRequestsPerSecond { get; set; } = 18;

        /// <summary>How many calls may wait for a rate-limit token before being rejected.</summary>
        public int RateLimitQueueLimit { get; set; } = 200;

        /// <summary>Retries after HTTP 429, honouring Retry-After.</summary>
        public int Max429Retries { get; set; } = 3;

        /// <summary>Upper bound for a single Retry-After wait.</summary>
        public int MaxRetryAfterSeconds { get; set; } = 5;

        /// <summary>Consecutive failures (timeout/transport/5xx) that open the circuit.</summary>
        public int CircuitBreakerFailureThreshold { get; set; } = 5;

        /// <summary>How long the circuit stays open before a probe request is allowed.</summary>
        public int CircuitBreakerBreakSeconds { get; set; } = 30;

        public string PaymentEndpoint { get; set; } = "/api/payment";

        /// <summary>RTTQ endpoint. {MerchantId} is replaced; TransactionID is sent as a query string.</summary>
        public string TransactionQueryEndpoint { get; set; } =
            "/apirttq/query/Merchant/{MerchantId}";
    }

    public sealed class ReconciliationOptions
    {
        public const string SectionName = "Reconciliation";

        public bool Enabled { get; set; } = true;

        public int IntervalSeconds { get; set; } = 30;

        /// <summary>A payment is "stale" when still in flight this long after its last update.</summary>
        public int StaleAfterSeconds { get; set; } = 120;

        /// <summary>
        /// If Acme has no record (RTTQ 404) after this long, the request never arrived:
        /// the payment is closed as Declined.
        /// </summary>
        public int NotFoundGraceMinutes { get; set; } = 10;

        public int BatchSize { get; set; } = 50;
    }

    public sealed class AcmeCallbackOptions
    {
        public const string SectionName = "AcmeCallbacks";

        /// <summary>HTTP Basic credentials for Payment Advice.</summary>
        public string AdviceUsername { get; set; } = string.Empty;

        public string AdvicePassword { get; set; } = string.Empty;

        /// <summary>HMAC-SHA256 secret for the Switch webhook (x-signature).</summary>
        public string SwitchSecret { get; set; } = string.Empty;
    }
}
