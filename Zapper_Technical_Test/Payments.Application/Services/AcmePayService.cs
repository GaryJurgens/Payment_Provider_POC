using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using System.Text;
using System.Text.Json;

using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    // The service uses its own timeout so it can distinguish a request timeout
    // from cancellation by the caller. Bearer auth is configured on the HttpClient.
    public sealed class AcmePayService : IAcmePayService
    {
        private readonly HttpClient _httpClient;
        private readonly AcmePayOptions _options;
        private readonly ILogger<AcmePayService> _logger;

        // Acme uses PascalCase, matching the DTO property names.
        private static readonly JsonSerializerOptions JsonOptions =
            new()
            {
                PropertyNamingPolicy = null,
                PropertyNameCaseInsensitive = true
            };

        public AcmePayService(
            HttpClient httpClient,
            IOptions<AcmePayOptions> options,
            ILogger<AcmePayService> logger)
        {
            _httpClient = httpClient;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<AcmePaymentResponseDto> SubmitPaymentAsync(
            AcmePaymentRequestDto request,
            CancellationToken cancellationToken)
        {
            var json = JsonSerializer.Serialize(request, JsonOptions);

            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var timeoutCts =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

            var transactionId = request.PaymentRequest.TransactionID;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                using var response = await _httpClient.PostAsync(
                    _options.PaymentEndpoint, content, timeoutCts.Token);

                var responseBody = await response.Content.ReadAsStringAsync(timeoutCts.Token);

                _logger.LogInformation(
                    "Acme POST payment TransactionID {TransactionId} -> HTTP {Status} in {ElapsedMs}ms",
                    transactionId, (int)response.StatusCode, stopwatch.ElapsedMilliseconds);

                if (!response.IsSuccessStatusCode)
                {
                    throw new AcmeApiException(
                        $"Acme returned HTTP {(int)response.StatusCode}.",
                        response.StatusCode,
                        responseBody);
                }

                var result = JsonSerializer.Deserialize<AcmePaymentResponseDto>(
                    responseBody, JsonOptions);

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
                // The payment may have reached the acquirer. Never resubmit with
                // a new TransactionID; reconcile with RTTQ instead.
                _logger.LogWarning(
                    "Acme POST payment TransactionID {TransactionId} timed out after {ElapsedMs}ms",
                    transactionId, stopwatch.ElapsedMilliseconds);
                throw new AcmeTimeoutException("The Acme payment request timed out.");
            }
            catch (HttpRequestException ex)
            {
                // Connection dropped mid-flight: outcome is equally uncertain.
                _logger.LogWarning(ex,
                    "Acme POST payment TransactionID {TransactionId} failed in transit after {ElapsedMs}ms",
                    transactionId, stopwatch.ElapsedMilliseconds);
                throw new AcmeTimeoutException(
                    "The Acme payment request failed in transit.", ex);
            }
            catch (JsonException ex)
            {
                // Acme answered 2xx but the body was unreadable: outcome uncertain.
                _logger.LogError(ex,
                    "Acme POST payment TransactionID {TransactionId}: unreadable response body",
                    transactionId);
                throw new AcmeTimeoutException(
                    "The Acme payment response could not be read.", ex);
            }
        }

        public async Task<AcmeRttqResponseDto?> QueryTransactionAsync(
            string transactionId,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(transactionId))
            {
                throw new ArgumentException("TransactionId is required.", nameof(transactionId));
            }

            var endpoint =
                _options.TransactionQueryEndpoint.Replace(
                    "{MerchantId}",
                    Uri.EscapeDataString(_options.MerchantId),
                    StringComparison.Ordinal)
                + "?TransactionID=" + Uri.EscapeDataString(transactionId);

            using var response = await _httpClient.GetAsync(endpoint, cancellationToken);

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new AcmeApiException(
                    $"Acme RTTQ returned HTTP {(int)response.StatusCode}.",
                    response.StatusCode,
                    responseBody);
            }

            return JsonSerializer.Deserialize<AcmeRttqResponseDto>(responseBody, JsonOptions);
        }
    }
}
