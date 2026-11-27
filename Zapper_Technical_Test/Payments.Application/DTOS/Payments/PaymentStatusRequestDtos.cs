namespace Zapper_Technical_Test.Payments.Application.DTOS.Payments
{
    public sealed record GetPaymentStatusRequestDto
    {
        public Guid PaymentId { get; init; }
    }

    public sealed record GetPaymentStatusByAppPaymentIdRequestDto
    {
        public string AppPaymentId { get; init; } = string.Empty;
    }
}
