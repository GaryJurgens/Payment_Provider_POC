namespace Zapper_Technical_Test.Payments.Application.Exceptions
{
    public sealed class AcmeTimeoutException : Exception
    {
        public AcmeTimeoutException(string message)
            : base(message)
        {
        }

        public AcmeTimeoutException(
            string message,
            Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
