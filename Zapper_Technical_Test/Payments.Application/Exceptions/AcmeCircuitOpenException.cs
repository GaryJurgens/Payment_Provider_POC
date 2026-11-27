namespace Zapper_Technical_Test.Payments.Application.Exceptions
{
    /// <summary>
    /// Thrown without calling Acme while the circuit breaker is open. Nothing was sent,
    /// so (unlike a timeout) the outcome is NOT uncertain.
    /// </summary>
    public sealed class AcmeCircuitOpenException : Exception
    {
        public TimeSpan RetryAfter { get; }

        public AcmeCircuitOpenException(TimeSpan retryAfter)
            : base($"Acme circuit breaker is open; retry in {retryAfter.TotalSeconds:F0}s.")
        {
            RetryAfter = retryAfter;
        }
    }
}
