using System.Net;

namespace Zapper_Technical_Test.Payments.Application.Exceptions
{
    public class AcmeApiException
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
}
