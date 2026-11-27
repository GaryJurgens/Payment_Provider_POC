namespace Zapper_Technical_Test.Payments.Application.Exceptions
{
    /// <summary>
    /// Raised when a callback references a payment we cannot find yet.
    /// The callback endpoint must return a non-200 so Acme retries it.
    /// </summary>
    public sealed class PaymentNotFoundException : Exception
    {
        public PaymentNotFoundException(string message) : base(message)
        {
        }
    }
}
