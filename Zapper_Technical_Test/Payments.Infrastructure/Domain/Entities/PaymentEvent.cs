namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    // The ExternalEventId supports notification deduplication.
    public class PaymentEvent
    {

        public Guid PayemntEventId { get; set; }

        public Guid PaymentId { get; set; }

        public string EventType { get; set; } = "";

        public PaymentStatus PreviousStatus { get; set; }

        public PaymentStatus NewStatus { get; set; }

        public long Amount { get; set; }

        public string CurrencyCode { get; set; } = "ZAR";

        public string? ExternalEventId { get; set; }

        public DateTime EventDateTimeUtc { get; set; }

        public DateTime RecordedAtUtc { get; set; }

        public Payment Payment { get; set; } = null!;
    }
}
