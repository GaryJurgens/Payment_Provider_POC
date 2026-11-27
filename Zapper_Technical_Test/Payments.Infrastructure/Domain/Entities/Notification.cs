namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    // This entity helps investigate, Duplicate notifications, Invalid signatures, Processing failures.
    // Notifications received before the payment state was updated.
    // Notifications that could not be matched to a payment.
    // Stores the original payload as JSON text or a database JSON type.

    public class Notification
    {

        public Guid NotificationId { get; set; }

        public Guid? PaymentId { get; set; }

        public string NotificationType { get; set; } = "";

        public string ExternalEventId { get; set; } = "";

        public string Payload { get; set; } = "";

        public bool SignatureValid { get; set; }

        public bool Processed { get; set; }

        public string? ProcessingError { get; set; }

        public DateTime ReceivedAtUtc { get; set; }

        public DateTime? ProcessedAtUtc { get; set; }

    }
}
