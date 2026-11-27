namespace Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities
{
    // Use long for monetary values.

    // The Acme API expects the amount in the smallest currency unit.For example, 1999 represents R19.99. so 1c
    public class Payment
    {

        public Guid PaymentId { get; set; }

        public Guid AppPaymentId { get; set; }

        public Guid CustomerId { get; set; }

        public Guid SubMerchantId { get; set; }

        public Guid StoredCardId { get; set; }

        public Guid AcmeTransactionId { get; set; }

        public string OrderNumber { get; set; } = "";

        public string RetrievalReferenceNumber { get; set; } = "";

        public long Amount { get; set; }

        public long? AuthorisedAmount { get; set; }

        public string CurrencyCode { get; set; } = "ZAR";

        public PaymentStatus Status { get; set; }

        public string? AcmeResponseCode { get; set; }

        public string? AcmeResponseDescription { get; set; }

        public string? AcmeAuthCode { get; set; }

        public string? AcmeReconId { get; set; }

        public DateTime CreatedAtUtc { get; set; }

        public DateTime UpdatedAtUtc { get; set; }

        public Customer Customer { get; set; } = null!;

        public SubMerchant SubMerchant { get; set; } = null!;

        public StoredCard StoredCard { get; set; } = null!;

        public ICollection<PaymentEvent> Events { get; set; }
            = new List<PaymentEvent>();
        public string TransactionId { get; internal set; }
    }
}
