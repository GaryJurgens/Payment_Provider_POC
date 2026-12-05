namespace Veridian_Payments.Payments.Application.DTOS.Acme
{
    
    public sealed record AcmeCardDto
    {
        public string Token { get; init; } = string.Empty;
    }
}
