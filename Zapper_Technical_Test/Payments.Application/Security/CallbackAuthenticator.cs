using System.Security.Cryptography;
using System.Text;

namespace Zapper_Technical_Test.Payments.Application.Security
{
    public static class CallbackAuthenticator
    {
        /// <summary>HMAC-SHA256 over the exact raw body, Base64, compared in constant time.</summary>
        public static bool IsValidSwitchSignature(byte[] rawBody, string? signatureHeader, string secret)
        {
            if (string.IsNullOrEmpty(signatureHeader) || string.IsNullOrEmpty(secret))
            {
                return false;
            }

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var expected = hmac.ComputeHash(rawBody);

            byte[] provided;
            try
            {
                provided = Convert.FromBase64String(signatureHeader.Trim());
            }
            catch (FormatException)
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(expected, provided);
        }

        /// <summary>HTTP Basic authentication for Payment Advice.</summary>
        public static bool IsValidBasicAuth(string? authorizationHeader, string username, string password)
        {
            const string prefix = "Basic ";
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password) ||
                authorizationHeader is null ||
                !authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            byte[] decoded;
            try
            {
                decoded = Convert.FromBase64String(authorizationHeader[prefix.Length..].Trim());
            }
            catch (FormatException)
            {
                return false;
            }

            var expected = Encoding.UTF8.GetBytes($"{username}:{password}");
            return CryptographicOperations.FixedTimeEquals(decoded, expected);
        }
    }
}
