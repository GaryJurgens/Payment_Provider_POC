namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    // The assignment states that Acme returns a token when the customer adds a card. The service stores this token and uses it for future payments.
    public class StoredCard
    {

        public Guid StoredCardId { get; set; }

        public string AcmeToken { get; set; } = "";

        public Guid CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;
    }
}
