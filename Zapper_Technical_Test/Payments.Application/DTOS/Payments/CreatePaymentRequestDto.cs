namespace Zapper_Technical_Test.Payments.Application.DTOS.Payments
{
    

    public sealed record CreatePaymentRequestDto
    {
        public Guid CustomerId { get; init; }

        public Guid SubMerchantId { get; init; }

        public long Amount { get; init; }

        public string AppPaymentId { get; init; } = string.Empty;

        public string? Channel { get; init; }
    }
}
