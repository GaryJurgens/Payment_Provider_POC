namespace Zapper_Technical_Test.Payments.Infrastructure.Domain
{
    public enum PaymentStatus
    {
        Pending,
        Processing,
        Unknown,
        Approved,
        Declined,
        Reversed,
        Refunded,
        PartiallyRefunded
    }

    public static class PaymentEventTypes
    {
        public const string PaymentCreated = "PaymentCreated";
        public const string AcmeResponse = "AcmeResponse";
        public const string AcmeTimeout = "AcmeTimeout";
        public const string PaymentAdvice = "PaymentAdvice";
        public const string Reversal = "Reversal";
        public const string Refund = "Refund";

        /// <summary>Appended when an event was recorded but changed nothing.</summary>
        public const string IgnoredSuffix = ".Ignored";
    }
}
