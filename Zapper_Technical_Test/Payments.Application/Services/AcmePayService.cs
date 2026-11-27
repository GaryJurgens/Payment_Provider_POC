
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
namespace Zapper_Technical_Test.Payments.Application.Services
{

    // The service uses its own cancellation timeout. This lets it distinguish a request timeout from cancellation by the caller.



    public sealed class AcmePayService : IAcmePayService
    {
        private readonly HttpClient _httpClient;
        private readonly AcmePayOptions _options;

        private static readonly JsonSerializerOptions JsonOptions =
            new()
            {
                PropertyNamingPolicy = null,
                PropertyNameCaseInsensitive = false
            };

        public AcmePayService(
            HttpClient httpClient,
            IOptions<AcmePayOptions> options)
        {
            _httpClient = httpClient;
            _options = options.Value;
        }

        public async Task<AcmePaymentResponseDto> SubmitPaymentAsync(
            AcmePaymentRequestDto request,
            CancellationToken cancellationToken)
        {
            var json = JsonSerializer.Serialize(
                request,
                JsonOptions);

            using var content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json");

            using var timeoutCts =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken);

            timeoutCts.CancelAfter(
                TimeSpan.FromSeconds(_options.TimeoutSeconds));

            try
            {
                using var response = await _httpClient.PostAsync(
                    _options.PaymentEndpoint,
                    content,
                    timeoutCts.Token);

                var responseBody =
                    await response.Content.ReadAsStringAsync(
                        cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    throw new AcmeApiException(
                        $"Acme returned HTTP " +
                        $"{(int)response.StatusCode}.",
                        response.StatusCode,
                        responseBody);
                }

                var result =
                    JsonSerializer.Deserialize<AcmePaymentResponseDto>(
                        responseBody,
                        JsonOptions);

                if (result is null)
                {
                    throw new AcmeApiException(
                        "Acme returned an empty response.",
                        response.StatusCode,
                        responseBody);
                }

                return result;
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested)
            {
                // The caller did not cancel the operation.
                // The HTTP request timed out.
                //
                // The payment may have reached Acme.
                // Do not retry this POST automatically.

                throw new AcmeTimeoutException(
                    "The Acme payment request timed out.");
            }
        }

        public async Task<AcmeRttqResponseDto?> QueryTransactionAsync(
            string transactionId,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(transactionId))
            {
                throw new ArgumentException(
                    "TransactionId is required.",
                    nameof(transactionId));
            }

            var endpoint =
                _options.TransactionQueryEndpoint.Replace(
                    "{transactionId}",
                    Uri.EscapeDataString(transactionId),
                    StringComparison.Ordinal);

            using var response = await _httpClient.GetAsync(
                endpoint,
                cancellationToken);

            var responseBody =
                await response.Content.ReadAsStringAsync(
                    cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new AcmeApiException(
                    $"Acme RTTQ returned HTTP " +
                    $"{(int)response.StatusCode}.",
                    response.StatusCode,
                    responseBody);
            }

            var result =
                JsonSerializer.Deserialize<AcmeRttqResponseDto>(
                    responseBody,
                    JsonOptions);

            return result;
        }
    }
}
