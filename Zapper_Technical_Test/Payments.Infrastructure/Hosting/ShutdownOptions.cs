namespace Zapper_Technical_Test.Payments.Infrastructure.Hosting
{
    public sealed class ShutdownOptions
    {
        public const string SectionName = "Shutdown";

        /// <summary>
        /// Maximum time (seconds) allowed for soft shutdown draining before forcing stop
        /// (applied to HostOptions.ShutdownTimeout).
        /// </summary>
        public int TimeoutSeconds { get; set; } = 35;

        /// <summary>
        /// Optional delay (seconds) after shutdown starts while /health returns 503, allowing
        /// an ALB or reverse proxy time to stop routing new traffic before draining completes.
        /// </summary>
        public int DrainGraceSeconds { get; set; } = 0;

        /// <summary>
        /// When true, new non-health requests arriving after shutdown begins are rejected
        /// immediately with 503 Service Unavailable while already-running requests finish.
        /// </summary>
        public bool RejectNewRequestsDuringShutdown { get; set; } = true;

        /// <summary>Retry-After header value (seconds) returned on 503 shutdown rejections.</summary>
        public int RetryAfterSeconds { get; set; } = 5;
    }
}
