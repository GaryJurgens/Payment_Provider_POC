namespace Zapper_Technical_Test.Payments.Application.DTOS.Acme
{
    
    public sealed record AcmeCardDto
    {
        public string Token { get; init; } = string.Empty;
    }
}
