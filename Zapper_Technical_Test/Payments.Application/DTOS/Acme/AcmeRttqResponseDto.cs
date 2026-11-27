namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    /// <summary>Real Time Transaction Query: same envelope as a payment response.</summary>
    public class AcmeRttqResponseDto
    {
        public AcmeMessageHeaderDto? MessageHeader { get; set; }

        public AcmePaymentResponseBodyDto PaymentResponse { get; set; } = new();
    }
}
