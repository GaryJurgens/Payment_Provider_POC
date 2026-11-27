using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Zapper_Technical_Test.Payments.Application.DTOS.Notifications;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    /// <summary>
    /// Processes Payment Advice and Switch callbacks. For each callback the
    /// notification record, payment update and payment event are committed in
    /// ONE transaction. Callback authentication is done by the API layer.
    /// </summary>
    public sealed class PaymentNotificationService : IPaymentNotificationService
    {
        private readonly IPaymentRepository _paymentRepository;
        private readonly IPaymentNotificationRepository _notificationRepository;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<PaymentNotificationService> _logger;

        public PaymentNotificationService(
            IPaymentRepository paymentRepository,
            IPaymentNotificationRepository notificationRepository,
            IUnitOfWork unitOfWork,
            ILogger<PaymentNotificationService> logger)
        {
            _logger = logger;
            _paymentRepository = paymentRepository;
            _notificationRepository = notificationRepository;
            _unitOfWork = unitOfWork;
        }

        public async Task ProcessPaymentAdviceAsync(
            AcmePaymentAdviceDto notification,
            CancellationToken cancellationToken,
            string? rawPayload = null)
        {
            ValidatePaymentAdvice(notification);

            // Payment Advice has no unique event id: derive a stable key.
            var eventId = CreatePaymentAdviceEventId(notification);

            await RunOnceAsync(eventId, async () =>
            {
                var payment = await FindPaymentForAdviceAsync(notification, cancellationToken)
                    ?? throw new PaymentNotFoundException(
                        $"Payment not found for TransactionID {notification.TransactionID}.");

                var previous = payment.Status;
                string? note = null;
                var eventType = PaymentEventTypes.PaymentAdvice;

                if (!string.Equals(
                        payment.RetrievalReferenceNumber,
                        notification.RetrievalReferenceNumber,
                        StringComparison.Ordinal))
                {
                    note = "Advice RRN does not match the payment RRN; ignored.";
                }
                else
                {
                    // ResponseCode "00" is approval; TransactionStatus alone is not.
                    var approved = notification.ResponseCode == "00";
                    var target = approved ? PaymentStatus.Approved : PaymentStatus.Declined;

                    if (payment.TryTransition(target))
                    {
                        payment.AcmeResponseCode = notification.ResponseCode;
                        payment.AcmeResponseDescription = notification.ResponseDescription;
                        payment.AcmeAuthCode = notification.AuthCode;
                        payment.AcmeReconId = notification.ReconID;
                        if (approved)
                        {
                            payment.AuthorisedAmount =
                                notification.Amount > 0 ? notification.Amount : payment.Amount;
                        }
                    }
                    else if (payment.Status == target)
                    {
                        note = "Advice repeats the current state; no change.";
                    }
                    else
                    {
                        // e.g. late advice after a reversal/refund: never overwrite.
                        note = $"Late advice ignored: payment is already {payment.Status}.";
                    }
                }

                if (note is not null)
                {
                    eventType += PaymentEventTypes.IgnoredSuffix;
                    _logger.LogWarning(
                        "Payment Advice for payment {PaymentId} (TransactionID {TransactionId}) made no change: {Note}",
                        payment.PaymentId, notification.TransactionID, note);
                }
                else
                {
                    _logger.LogInformation(
                        "Payment Advice applied to payment {PaymentId}: {Previous} -> {Status}",
                        payment.PaymentId, previous, payment.Status);
                }

                await StoreAsync(
                    payment, eventId, "PaymentAdvice", notification, rawPayload,
                    eventType, previous, notification.Amount,
                    notification.TransactionDateTime, note, cancellationToken);
            }, cancellationToken);
        }

        public async Task ProcessTransactionStatusAsync(
            AcmeTransactionStatusDto notification,
            CancellationToken cancellationToken,
            string? rawPayload = null)
        {
            ValidateTransactionStatus(notification);

            // Switch events carry a unique transactionUUID.
            var eventId = notification.TransactionUUID;

            await RunOnceAsync(eventId, async () =>
            {
                // Switch events identify the original payment by RRN.
                var payment = await _paymentRepository.GetByRetrievalReferenceNumberAsync(
                        notification.Rrn, cancellationToken)
                    ?? throw new PaymentNotFoundException(
                        $"Payment not found for RRN {notification.Rrn}.");

                var previous = payment.Status;
                var eventType = notification.TransactionType; // Reversal | Refund
                string? note = null;

                if (!notification.IsApproved || notification.TxResultCode != "00")
                {
                    note = "Switch event was not approved; no state change.";
                }
                else if (!string.Equals(
                        notification.CurrencyCode, payment.CurrencyCode,
                        StringComparison.OrdinalIgnoreCase))
                {
                    note = "Currency mismatch; no state change.";
                }
                else if (notification.TransactionType == "Reversal")
                {
                    payment.TryApplyReversal(out note);
                }
                else
                {
                    payment.TryApplyRefund(notification.TransactionAmount, out note);
                }

                if (note is not null)
                {
                    eventType += PaymentEventTypes.IgnoredSuffix;
                    _logger.LogWarning(
                        "{Type} {EventId} for payment {PaymentId} made no change: {Note}",
                        notification.TransactionType, eventId, payment.PaymentId, note);
                }
                else
                {
                    _logger.LogInformation(
                        "{Type} {EventId} applied to payment {PaymentId}: {Previous} -> {Status}",
                        notification.TransactionType, eventId, payment.PaymentId, previous, payment.Status);
                }

                await StoreAsync(
                    payment, eventId, notification.TransactionType, notification, rawPayload,
                    eventType, previous, notification.TransactionAmount,
                    notification.TransactionDateTime, note, cancellationToken);
            }, cancellationToken);
        }

        // ---- helpers -------------------------------------------------------

        /// <summary>
        /// Runs <paramref name="work"/> in a transaction unless this event id was
        /// already processed. A concurrent duplicate loses on the unique index and
        /// is treated as already processed.
        /// </summary>
        private async Task RunOnceAsync(
            string eventId,
            Func<Task> work,
            CancellationToken cancellationToken)
        {
            try
            {
                await _unitOfWork.ExecuteInTransactionAsync(async () =>
                {
                    if (await _notificationRepository.ExistsAsync(eventId, cancellationToken))
                    {
                        _logger.LogInformation("Duplicate notification {EventId} ignored", eventId);
                        return;
                    }

                    await work();
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                }, cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                _unitOfWork.ClearTracking();

                if (!await _notificationRepository.ExistsAsync(eventId, cancellationToken))
                {
                    _logger.LogError(ex,
                        "Failed to process notification {EventId}; a non-200 reply makes Acme retry", eventId);
                    throw; // genuine failure (incl. concurrency conflict): let Acme retry
                }

                _logger.LogInformation(
                    "Concurrent duplicate of notification {EventId} lost the race; treated as processed", eventId);
            }
        }

        private async Task StoreAsync(
            Payment payment,
            string eventId,
            string notificationType,
            object dto,
            string? rawPayload,
            string eventType,
            PaymentStatus previous,
            long amount,
            DateTime? eventTime,
            string? note,
            CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;

            await _notificationRepository.AddAsync(new Notification
            {
                NotificationId = Medo.Uuid7.NewGuid(),
                PaymentId = payment.PaymentId,
                NotificationType = notificationType,
                ExternalEventId = eventId,
                Payload = rawPayload ?? JsonSerializer.Serialize(dto),
                SignatureValid = true, // authenticated by the API layer before this call
                Processed = true,
                ProcessingError = note,
                ReceivedAtUtc = now,
                ProcessedAtUtc = now
            }, cancellationToken);

            await _paymentRepository.AddPaymentEventAsync(
                PaymentEventFactory.Create(
                    payment, eventType, previous, amount, eventId, eventTime),
                cancellationToken);
        }

        private async Task<Payment?> FindPaymentForAdviceAsync(
            AcmePaymentAdviceDto notification,
            CancellationToken cancellationToken)
        {
            if (Guid.TryParse(notification.TransactionID, out var transactionId))
            {
                var byTransaction = await _paymentRepository.GetByAcmeTransactionIdAsync(
                    transactionId, cancellationToken);
                if (byTransaction is not null)
                {
                    return byTransaction;
                }
            }

            return await _paymentRepository.GetByRetrievalReferenceNumberAsync(
                notification.RetrievalReferenceNumber, cancellationToken);
        }

        private static string CreatePaymentAdviceEventId(AcmePaymentAdviceDto n) =>
            string.Join("|", "advice", n.TransactionID, n.RequestType,
                n.TransactionStatus, n.ResponseCode, n.RetrievalReferenceNumber);

        private static void ValidatePaymentAdvice(AcmePaymentAdviceDto notification)
        {
            ArgumentNullException.ThrowIfNull(notification);

            if (string.IsNullOrWhiteSpace(notification.TransactionID))
                throw new ArgumentException("TransactionID is required.");

            if (string.IsNullOrWhiteSpace(notification.RetrievalReferenceNumber))
                throw new ArgumentException("RetrievalReferenceNumber is required.");

            if (string.IsNullOrWhiteSpace(notification.ResponseCode))
                throw new ArgumentException("ResponseCode is required.");
        }

        private static void ValidateTransactionStatus(AcmeTransactionStatusDto notification)
        {
            ArgumentNullException.ThrowIfNull(notification);

            if (string.IsNullOrWhiteSpace(notification.TransactionUUID))
                throw new ArgumentException("TransactionUUID is required.");

            if (string.IsNullOrWhiteSpace(notification.Rrn))
                throw new ArgumentException("RRN is required.");

            if (notification.TransactionType is not ("Reversal" or "Refund"))
                throw new ArgumentException("TransactionType must be Reversal or Refund.");
        }
    }
}
