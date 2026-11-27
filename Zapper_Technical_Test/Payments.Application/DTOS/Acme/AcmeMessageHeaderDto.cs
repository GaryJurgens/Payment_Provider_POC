namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    public sealed record AcmeMessageHeaderDto
    {
        public DateTime MessageDateTime { get; init; }

        public string MessageID { get; init; } = string.Empty;

        public string Channel { get; init; } = "App";
    }
}
