namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    public sealed record AcmeResponseDetailDto
    {
        public string Source { get; init; } = string.Empty;

        public string Code { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public string ClientMessage { get; init; } = string.Empty;
    }
}
