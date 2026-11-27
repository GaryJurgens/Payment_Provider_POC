namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    public sealed record AcmePaymentRequestDto
    {
        public AcmeMessageHeaderDto MessageHeader { get; init; }
            = new();

        public AcmePaymentRequestBodyDto PaymentRequest { get; init; }
            = new();
    }
}
