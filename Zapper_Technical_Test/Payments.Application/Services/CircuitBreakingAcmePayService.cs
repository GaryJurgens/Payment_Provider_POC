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

        public CircuitBreakingAcmePayService(IAcmePayService inner, AcmeCircuitBreaker breaker)
        {
            _inner = inner;
            _breaker = breaker;
        }

        public Task<AcmePaymentResponseDto> SubmitPaymentAsync(
            AcmePaymentRequestDto request,
            CancellationToken cancellationToken) =>
            ExecuteAsync(() => _inner.SubmitPaymentAsync(request, cancellationToken));

        public Task<AcmeRttqResponseDto?> QueryTransactionAsync(
            string transactionId,
            CancellationToken cancellationToken) =>
            ExecuteAsync(() => _inner.QueryTransactionAsync(transactionId, cancellationToken));

        private async Task<T> ExecuteAsync<T>(Func<Task<T>> call)
        {
            if (!_breaker.TryAcquire(out var retryIn))
            {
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
