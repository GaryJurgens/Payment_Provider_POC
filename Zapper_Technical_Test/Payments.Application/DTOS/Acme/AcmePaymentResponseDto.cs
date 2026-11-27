namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    public sealed record AcmePaymentResponseDto
    {
        public AcmeMessageHeaderDto MessageHeader { get; init; }
            = new();

        public AcmePaymentResponseBodyDto PaymentResponse { get; init; }
            = new();
    }
}
