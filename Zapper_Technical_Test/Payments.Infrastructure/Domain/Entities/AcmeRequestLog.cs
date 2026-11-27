namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    // useful for troubleshooting the Acme integration.
    public class AcmeRequestLog
    {
        public Guid AcmeRequestLogId { get; set; }

        public Guid PaymentId { get; set; }

        public string RequestType { get; set; } = "";

        public string RequestMessageId { get; set; } = "";

        public string? ResponseMessageId { get; set; }

        public int? HttpStatusCode { get; set; }

        public string? RequestPayload { get; set; }

        public string? ResponsePayload { get; set; }

        public string? ErrorMessage { get; set; }

        public long DurationMilliseconds { get; set; }

        public DateTime CreatedAtUtc { get; set; }
    }
}
