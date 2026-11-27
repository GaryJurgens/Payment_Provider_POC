using Microsoft.Extensions.Logging;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    public sealed class PaymentStatusService : IPaymentStatusService
    {
        private readonly IPaymentRepository _paymentRepository;
        private readonly IPaymentReconciliationService _reconciliation;
        private readonly ILogger<PaymentStatusService> _logger;

        public PaymentStatusService(
            IPaymentRepository paymentRepository,
            IPaymentReconciliationService reconciliation,
            ILogger<PaymentStatusService> logger)
        {
            _paymentRepository = paymentRepository;
            _reconciliation = reconciliation;
            _logger = logger;
        }

        public async Task<PaymentStatusResponseDto?> GetStatusAsync(
            Guid paymentId,
            CancellationToken cancellationToken)
        {
            var payment = await _paymentRepository.GetByIdAsync(paymentId, cancellationToken);
            return payment is null ? null : await BuildAsync(payment, cancellationToken);
        }

        public async Task<PaymentStatusResponseDto?> GetStatusByAppPaymentIdAsync(
            string appPaymentId,
            CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(appPaymentId, out var parsed))
            {
                throw new ArgumentException(
                    "AppPaymentId must be a valid GUID.",
                    nameof(appPaymentId));
            }

            var payment = await _paymentRepository.GetByAppPaymentIdAsync(parsed, cancellationToken);
            return payment is null ? null : await BuildAsync(payment, cancellationToken);
        }

        // An in-flight payment is resolved on demand via RTTQ; any failure there is
        // logged by the reconciliation service and the caller still gets the local state.
        private async Task<PaymentStatusResponseDto> BuildAsync(Payment payment, CancellationToken ct)
        {
            if (PaymentRules.IsInFlight(payment.Status))
            {
                _logger.LogDebug(
                    "Payment {PaymentId} is {Status}; reconciling with Acme", payment.PaymentId, payment.Status);
                await _reconciliation.ReconcileAsync(payment, ct);
            }

            return MapToResponse(payment);
        }

        private static PaymentStatusResponseDto MapToResponse(Payment payment) =>
            new()
            {
                PaymentId = payment.PaymentId,
                AppPaymentId = payment.AppPaymentId.ToString(),
                TransactionId = payment.AcmeTransactionId.ToString(),
                Status = payment.Status.ToString(),
                Amount = payment.Amount,
                RefundedAmount = payment.RefundedAmount,
                CurrencyCode = payment.CurrencyCode,
                ResponseCode = payment.AcmeResponseCode,
                CreatedAtUtc = payment.CreatedAtUtc,
                UpdatedAtUtc = payment.UpdatedAtUtc
            };
    }
}
