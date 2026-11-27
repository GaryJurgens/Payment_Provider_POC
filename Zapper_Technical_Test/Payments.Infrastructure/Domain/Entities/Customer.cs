namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    // The assignment requires a customer identifier and the customer's email address.
    public class Customer
    {
        public Guid CustomerId { get; set; }

        public string Email { get; set; } = "";

        public DateTime CreatedAtUtc { get; set; }

        public ICollection<StoredCard> StoredCards { get; set; }
            = new List<StoredCard>();

        public ICollection<Payment> Payments { get; set; }
            = new List<Payment>();
    }
}
