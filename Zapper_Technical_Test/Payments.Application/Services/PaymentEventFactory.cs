using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    internal static class PaymentEventFactory
    {
        public static PaymentEvent Create(
            Payment payment,
            string eventType,
            PaymentStatus previousStatus,
            long amount,
            string? externalEventId = null,
            DateTime? eventTimeUtc = null)
        {
            return new PaymentEvent
            {
                PayemntEventId = Medo.Uuid7.NewGuid(),
                PaymentId = payment.PaymentId,
                EventType = eventType,
                PreviousStatus = previousStatus,
                NewStatus = payment.Status,
                Amount = amount,
                CurrencyCode = payment.CurrencyCode,
                ExternalEventId = externalEventId,
                EventDateTimeUtc = ToUtc(eventTimeUtc ?? DateTime.UtcNow),
                RecordedAtUtc = DateTime.UtcNow
            };
        }

        // Acme sends SAST timestamps without an offset (Kind=Unspecified).
        public static DateTime ToUtc(DateTime value) => AcmeTime.ToUtc(value);
    }
}
