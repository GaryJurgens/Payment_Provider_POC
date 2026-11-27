namespace Zapper_Technical_Test.Payments.Application.Interfaces
{
    public sealed record AcmeRequestAuditEntry(
        Guid? PaymentId,
        string? TransactionId,
        string RequestType,
        string RequestMessageId,
        string? ResponseMessageId,
        int? HttpStatusCode,
        string? RequestPayload,
        string? ResponsePayload,
        string? ErrorMessage,
        long DurationMilliseconds);

    public interface IAcmeRequestLogWriter
    {
        Task WriteAsync(AcmeRequestAuditEntry entry, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Ambient correlation scope so outbound Acme calls (Payment / RTTQ) are linked
    /// to the originating PaymentId without altering IAcmePayService signatures.
    /// </summary>
    public static class AcmeAuditScope
    {
        private static readonly AsyncLocal<Guid?> Current = new();

        public static Guid? CurrentPaymentId => Current.Value;

        public static IDisposable Begin(Guid paymentId)
        {
            var previous = Current.Value;
            Current.Value = paymentId;
            return new Scope(previous);
        }

        private sealed class Scope(Guid? previous) : IDisposable
        {
            public void Dispose() => Current.Value = previous;
        }
    }
}
