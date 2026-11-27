namespace Zapper_Technical_Test.Payments.Application.DTOS.Payments
{
    public class CreatePaymentResponseDto
    {
        public Guid PaymentId { get; init; }

        public string AppPaymentId { get; init; } = string.Empty;

        public string TransactionId { get; init; } = string.Empty;

        public string Status { get; init; } = string.Empty;

        public string? Message { get; init; }
    }
}
