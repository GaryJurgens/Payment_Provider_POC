using System.Net;

namespace Veridian_Payments.Payments.Application.Exceptions
{
    public sealed class AcmeApiException : Exception
    {
        public HttpStatusCode StatusCode { get; }

        public string ResponseBody { get; }

        public AcmeApiException(
            string message,
            HttpStatusCode statusCode,
            string responseBody)
            : base(message)
        {
            StatusCode = statusCode;
            ResponseBody = responseBody;
        }
    }
}
