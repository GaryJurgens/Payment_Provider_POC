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
        private readonly IOptionsMonitor<AcmePayOptions> _optionsMonitor;
        private readonly ILogger<AcmePayService> _logger;
        private readonly IAcmeRequestLogWriter? _auditWriter;

        // Acme uses PascalCase, matching the DTO property names.
        private static readonly JsonSerializerOptions JsonOptions =
            new()
            {
                PropertyNamingPolicy = null,
                PropertyNameCaseInsensitive = true
            };

        public AcmePayService(
            HttpClient httpClient,
            IOptionsMonitor<AcmePayOptions> optionsMonitor,
            ILogger<AcmePayService> logger,
            IAcmeRequestLogWriter? auditWriter = null)
        {
            _httpClient = httpClient;
            _optionsMonitor = optionsMonitor;
            _logger = logger;
            _auditWriter = auditWriter;
        }

        public async Task<AcmePaymentResponseDto> SubmitPaymentAsync(
            AcmePaymentRequestDto request,
            CancellationToken cancellationToken)
        {
            var options = _optionsMonitor.CurrentValue;
            var json = JsonSerializer.Serialize(request, JsonOptions);

            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var timeoutCts =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

            var transactionId = request.PaymentRequest.TransactionID;
            var requestMessageId = request.MessageHeader.MessageID;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            int? httpStatusCode = null;
            string? responseBody = null;
            string? responseMessageId = null;
            string? errorMessage = null;

            try
            {
                using var response = await _httpClient.PostAsync(
                    options.PaymentEndpoint, content, timeoutCts.Token);

                httpStatusCode = (int)response.StatusCode;
                responseBody = await response.Content.ReadAsStringAsync(timeoutCts.Token);
                responseMessageId = TryExtractResponseMessageId(responseBody);

                _logger.LogInformation(
                    "Acme POST payment TransactionID {TransactionId} -> HTTP {Status} in {ElapsedMs}ms",
                    transactionId, httpStatusCode, stopwatch.ElapsedMilliseconds);

                if (!response.IsSuccessStatusCode)
                {
                    errorMessage = $"Acme returned HTTP {httpStatusCode}.";
                    throw new AcmeApiException(
                        errorMessage,
                        response.StatusCode,
                        responseBody);
                }

                var result = JsonSerializer.Deserialize<AcmePaymentResponseDto>(
                    responseBody, JsonOptions);

                if (result is null)
                {
                    errorMessage = "Acme returned an empty response.";
                    throw new AcmeApiException(
                        errorMessage,
                        response.StatusCode,
                        responseBody);
                }

                responseMessageId ??= result.MessageHeader?.MessageID;
                return result;
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested)
            {
                // The payment may have reached the acquirer. Never resubmit with
                // a new TransactionID; reconcile with RTTQ instead.
                errorMessage = "The Acme payment request timed out.";
                _logger.LogWarning(
                    "Acme POST payment TransactionID {TransactionId} timed out after {ElapsedMs}ms",
                    transactionId, stopwatch.ElapsedMilliseconds);
                throw new AcmeTimeoutException(errorMessage);
            }
            catch (OperationCanceledException ex)
            {
                errorMessage = "The Acme payment request was cancelled.";
                _logger.LogWarning(ex,
                    "Acme POST payment TransactionID {TransactionId} cancelled after {ElapsedMs}ms",
                    transactionId, stopwatch.ElapsedMilliseconds);
                throw;
            }
            catch (HttpRequestException ex)
            {
                // Connection dropped mid-flight: outcome is equally uncertain.
                errorMessage = ex.Message;
                _logger.LogWarning(ex,
                    "Acme POST payment TransactionID {TransactionId} failed in transit after {ElapsedMs}ms",
                    transactionId, stopwatch.ElapsedMilliseconds);
                throw new AcmeTimeoutException(
                    "The Acme payment request failed in transit.", ex);
            }
            catch (JsonException ex)
            {
                // Acme answered 2xx but the body was unreadable: outcome uncertain.
                errorMessage = ex.Message;
                _logger.LogError(ex,
                    "Acme POST payment TransactionID {TransactionId}: unreadable response body",
                    transactionId);
                throw new AcmeTimeoutException(
                    "The Acme payment response could not be read.", ex);
            }
            finally
            {
                if (_auditWriter is not null)
                {
                    await _auditWriter.WriteAsync(new AcmeRequestAuditEntry(
                        AcmeAuditScope.CurrentPaymentId,
                        transactionId,
                        "Payment",
                        requestMessageId,
                        responseMessageId,
                        httpStatusCode,
                        json,
                        responseBody,
                        errorMessage,
                        stopwatch.ElapsedMilliseconds));
                }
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

            var options = _optionsMonitor.CurrentValue;
            var endpoint =
                options.TransactionQueryEndpoint.Replace(
                    "{MerchantId}",
                    Uri.EscapeDataString(options.MerchantId),
                    StringComparison.Ordinal)
                + "?TransactionID=" + Uri.EscapeDataString(transactionId);

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int? httpStatusCode = null;
            string? responseBody = null;
            string? responseMessageId = null;
            string? errorMessage = null;

            try
            {
                using var response = await _httpClient.GetAsync(endpoint, cancellationToken);

                httpStatusCode = (int)response.StatusCode;
                responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
                responseMessageId = TryExtractResponseMessageId(responseBody);

                _logger.LogInformation(
                    "Acme GET RTTQ TransactionID {TransactionId} -> HTTP {Status} in {ElapsedMs}ms",
                    transactionId, httpStatusCode, stopwatch.ElapsedMilliseconds);

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (!response.IsSuccessStatusCode)
                {
                    errorMessage = $"Acme RTTQ returned HTTP {httpStatusCode}.";
                    throw new AcmeApiException(
                        errorMessage,
                        response.StatusCode,
                        responseBody);
                }

                return JsonSerializer.Deserialize<AcmeRttqResponseDto>(responseBody, JsonOptions);
            }
            catch (Exception ex) when (ex is not AcmeApiException)
            {
                errorMessage = ex.Message;
                throw;
            }
            finally
            {
                if (_auditWriter is not null)
                {
                    await _auditWriter.WriteAsync(new AcmeRequestAuditEntry(
                        AcmeAuditScope.CurrentPaymentId,
                        transactionId,
                        "Rttq",
                        transactionId,
                        responseMessageId,
                        httpStatusCode,
                        endpoint,
                        responseBody,
                        errorMessage,
                        stopwatch.ElapsedMilliseconds));
                }
            }
        }

        private static string? TryExtractResponseMessageId(string? responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("MessageHeader", out var header) &&
                    header.ValueKind == JsonValueKind.Object &&
                    header.TryGetProperty("MessageID", out var msgId) &&
                    msgId.ValueKind == JsonValueKind.String)
                {
                    return msgId.GetString();
                }
            }
            catch (JsonException)
            {
                // Response may not be JSON (e.g., gateway proxy 502 HTML page).
            }

            return null;
        }
    }
}
