using System.Net.Http;
using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    /// <summary>
    /// Decorates <see cref="IAcmePayService"/> with the circuit breaker.
    /// Failures: timeouts, transport errors and 5xx. A 4xx (incl. 429/409) means Acme is
    /// alive, so it counts as a success for the breaker. Caller cancellation is neutral.
    /// </summary>
    public sealed class CircuitBreakingAcmePayService : IAcmePayService
    {
        private readonly IAcmePayService _inner;
        private readonly AcmeCircuitBreaker _breaker;
        private readonly IAcmeRequestLogWriter? _auditWriter;

        public CircuitBreakingAcmePayService(
            IAcmePayService inner,
            AcmeCircuitBreaker breaker,
            IAcmeRequestLogWriter? auditWriter = null)
        {
            _inner = inner;
            _breaker = breaker;
            _auditWriter = auditWriter;
        }

        public Task<AcmePaymentResponseDto> SubmitPaymentAsync(
            AcmePaymentRequestDto request,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                () => _inner.SubmitPaymentAsync(request, cancellationToken),
                "Payment",
                request.PaymentRequest.TransactionID,
                request.MessageHeader.MessageID);

        public Task<AcmeRttqResponseDto?> QueryTransactionAsync(
            string transactionId,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                () => _inner.QueryTransactionAsync(transactionId, cancellationToken),
                "Rttq",
                transactionId,
                transactionId);

        private async Task<T> ExecuteAsync<T>(
            Func<Task<T>> call,
            string requestType,
            string transactionId,
            string requestMessageId)
        {
            if (!_breaker.TryAcquire(out var retryIn))
            {
                if (_auditWriter is not null)
                {
                    await _auditWriter.WriteAsync(new AcmeRequestAuditEntry(
                        AcmeAuditScope.CurrentPaymentId,
                        transactionId,
                        requestType,
                        requestMessageId,
                        null,
                        null,
                        null,
                        null,
                        $"Acme circuit breaker is open; retry after {retryIn.TotalSeconds:F0}s.",
                        0));
                }

                throw new AcmeCircuitOpenException(retryIn);
            }

            try
            {
                var result = await call();
                _breaker.RecordSuccess();
                return result;
            }
            catch (AcmeTimeoutException)
            {
                _breaker.RecordFailure();
                throw;
            }
            catch (AcmeApiException ex) when ((int)ex.StatusCode >= 500)
            {
                _breaker.RecordFailure();
                throw;
            }
            catch (AcmeApiException)
            {
                _breaker.RecordSuccess();
                throw;
            }
            catch (HttpRequestException)
            {
                _breaker.RecordFailure();
                throw;
            }
            catch
            {
                _breaker.Release();
                throw;
            }
        }
    }
}
