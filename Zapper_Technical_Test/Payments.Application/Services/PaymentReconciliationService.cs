using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    /// <summary>
    /// Resolves payments whose outcome is uncertain (Acme timed out, answered Processing,
    /// or our process died after the call) via RTTQ, always with the ORIGINAL TransactionID.
    /// State changes go through <see cref="PaymentRules"/>, so a payment that is already
    /// Declined can never be turned into Approved by a late or out-of-order result.
    /// </summary>
    public sealed class PaymentReconciliationService : IPaymentReconciliationService
    {
        private readonly IPaymentRepository _paymentRepository;
        private readonly IAcmePayService _acmePayService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ReconciliationOptions _options;
        private readonly ILogger<PaymentReconciliationService> _logger;

        public PaymentReconciliationService(
            IPaymentRepository paymentRepository,
            IAcmePayService acmePayService,
            IUnitOfWork unitOfWork,
            IOptions<ReconciliationOptions> options,
            ILogger<PaymentReconciliationService> logger)
        {
            _paymentRepository = paymentRepository;
            _acmePayService = acmePayService;
            _unitOfWork = unitOfWork;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<int> ReconcileStaleAsync(CancellationToken cancellationToken)
        {
            var cutoff = DateTime.UtcNow.AddSeconds(-Math.Max(1, _options.StaleAfterSeconds));
            var stale = await _paymentRepository.GetStaleInFlightAsync(
                cutoff, Math.Max(1, _options.BatchSize), cancellationToken);

            var changed = 0;
            foreach (var payment in stale)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await ReconcileAsync(payment, cancellationToken))
                {
                    changed++;
                }
            }

            if (stale.Count > 0)
            {
                _logger.LogInformation(
                    "Reconciliation checked {Count} stale payment(s); {Changed} changed", stale.Count, changed);
            }

            return changed;
        }

        public async Task<bool> ReconcileAsync(Payment payment, CancellationToken cancellationToken)
        {
            if (!PaymentRules.IsInFlight(payment.Status))
            {
                return false;
            }

            try
            {
                using var _ = AcmeAuditScope.Begin(payment.PaymentId);
                var rttq = await _acmePayService.QueryTransactionAsync(
                    payment.AcmeTransactionId.ToString(), cancellationToken);

                if (rttq is null)
                {
                    return await HandleNotFoundAsync(payment, cancellationToken);
                }

                var body = rttq.PaymentResponse;
                if (string.Equals(body.TransactionStatus, "Processing", StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrEmpty(body.ResponseDetail?.Code))
                {
                    _logger.LogDebug(
                        "Payment {PaymentId} still unresolved at Acme", payment.PaymentId);
                    return false;
                }

                var previous = payment.Status;
                var approved = body.ResponseDetail!.Code == "00";
                var target = approved ? PaymentStatus.Approved : PaymentStatus.Declined;

                var changed = payment.TryTransition(target);
                if (changed)
                {
                    payment.AcmeResponseCode = body.ResponseDetail.Code;
                    payment.AcmeResponseDescription = body.ResponseDetail.Description;
                    payment.AcmeAuthCode = body.AuthCode;
                    payment.AcmeReconId = body.ReconID;
                    if (approved)
                    {
                        payment.AuthorisedAmount = body.AuthAmount ?? payment.Amount;
                    }
                }
                else
                {
                    _logger.LogWarning(
                        "RTTQ result {Target} ignored for payment {PaymentId}: already {Status}",
                        target, payment.PaymentId, payment.Status);
                }

                await SaveEventAsync(
                    payment,
                    changed ? PaymentEventTypes.AcmeResponse : PaymentEventTypes.AcmeResponse + PaymentEventTypes.IgnoredSuffix,
                    previous,
                    cancellationToken);

                _logger.LogInformation(
                    "RTTQ reconciled payment {PaymentId} (TransactionID {TransactionId}): {Previous} -> {Status}",
                    payment.PaymentId, payment.AcmeTransactionId, previous, payment.Status);

                return changed;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exceptions.AcmeCircuitOpenException ex)
            {
                _logger.LogInformation(
                    "Reconciliation of payment {PaymentId} skipped: Acme circuit open for {Seconds:F0}s",
                    payment.PaymentId, ex.RetryAfter.TotalSeconds);
                return false;
            }
            catch (DbUpdateConcurrencyException ex)
            {
                // Another node/callback updated the payment first: that result wins.
                _logger.LogInformation(ex,
                    "Payment {PaymentId} was updated concurrently during reconciliation", payment.PaymentId);
                _unitOfWork.ClearTracking();
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "RTTQ reconciliation failed for payment {PaymentId} (TransactionID {TransactionId})",
                    payment.PaymentId, payment.AcmeTransactionId);
                _unitOfWork.ClearTracking();
                return false;
            }
        }

        // Acme has no record. Within the grace period the request may still be in transit;
        // after it, the request never arrived (Acme keeps outcomes for 24h) so we close it.
        private async Task<bool> HandleNotFoundAsync(Payment payment, CancellationToken ct)
        {
            var age = DateTime.UtcNow - payment.CreatedAtUtc;
            if (age < TimeSpan.FromMinutes(Math.Max(1, _options.NotFoundGraceMinutes)))
            {
                _logger.LogInformation(
                    "Payment {PaymentId} not found at Acme yet (age {Age:F0}s); will retry",
                    payment.PaymentId, age.TotalSeconds);
                return false;
            }

            var previous = payment.Status;
            var changed = payment.TryTransition(PaymentStatus.Declined);
            if (changed)
            {
                payment.AcmeResponseCode = "NOT_FOUND";
                payment.AcmeResponseDescription = "Acme has no record of this transaction.";
            }

            await SaveEventAsync(
                payment,
                changed ? PaymentEventTypes.AcmeResponse : PaymentEventTypes.AcmeResponse + PaymentEventTypes.IgnoredSuffix,
                previous,
                ct);

            _logger.LogWarning(
                "Payment {PaymentId} (TransactionID {TransactionId}) closed as Declined: unknown to Acme after {Age:F0} min",
                payment.PaymentId, payment.AcmeTransactionId, age.TotalMinutes);

            return changed;
        }

        private async Task SaveEventAsync(
            Payment payment,
            string eventType,
            PaymentStatus previous,
            CancellationToken ct)
        {
            var eventAmount = payment.Status == PaymentStatus.Approved
                ? (payment.AuthorisedAmount ?? payment.Amount)
                : payment.Amount;

            await _paymentRepository.AddPaymentEventAsync(
                PaymentEventFactory.Create(payment, eventType, previous, eventAmount, "rttq|" + payment.AcmeTransactionId),
                ct);
            await _unitOfWork.SaveChangesAsync(ct);
        }
    }
}
