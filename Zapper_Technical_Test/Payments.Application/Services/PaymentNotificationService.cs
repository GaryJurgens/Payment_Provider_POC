namespace Zapper_Technical_Test.Payments.Application.Services
{
    using Zapper.Payments.Application.DTOs.Notifications;
    using Zapper.Payments.Application.Interfaces;
    using Zapper.Payments.Domain.Entities;
    using Zapper.Payments.Domain.Enums;
    using Zapper_Technical_Test.Payments.Application.DTOS.Notifications;
    using Zapper_Technical_Test.Payments.Application.Interfaces;
    using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
    using Zapper_Technical_Test.Payments.Infrastructure.Repositories;



    public sealed class PaymentNotificationService : IPaymentNotificationService

    {
        private readonly IPaymentRepository _paymentRepository;
        private readonly IPaymentNotificationRepository
            _notificationRepository;
        private readonly IUnitOfWork _unitOfWork;

        public PaymentNotificationService(
            IPaymentRepository paymentRepository,
            IPaymentNotificationRepository notificationRepository,
            IUnitOfWork unitOfWork)
        {
            _paymentRepository = paymentRepository;
            _notificationRepository = notificationRepository;
            _unitOfWork = unitOfWork;
        }

        public async Task ProcessPaymentAdviceAsync(
            AcmePaymentAdviceDto notification,
            CancellationToken cancellationToken)
        {
            ValidatePaymentAdvice(notification);

            var eventId = CreatePaymentAdviceEventId(notification);

            await _unitOfWork.ExecuteInTransactionAsync(
                async () =>
                {
                    // Ignore duplicate notifications.
                    var alreadyProcessed =
                        await _notificationRepository
                            .ExistsAsync(
                                eventId,
                                cancellationToken);

                    if (alreadyProcessed)
                    {
                        return;
                    }

                    var payment =
                        await _paymentRepository
                            .GetByTransactionIdAsync(
                                notification.TransactionID,
                                cancellationToken);

                    if (payment is null)
                    {
                        throw new InvalidOperationException(
                            $"Payment not found for TransactionID " +
                            $"{notification.TransactionID}.");
                    }

                    // Store the notification for audit purposes.
                    var notificationRecord =
                        CreateNotificationRecord(
                            eventId,
                            notification.TransactionID,
                            "PaymentAdvice",
                            notification.TransactionStatus);

                    await _notificationRepository.AddAsync(
                        notificationRecord,
                        cancellationToken);

                    // Apply the outcome.
                    ApplyPaymentAdvice(payment, notification);

                    payment.UpdatedAtUtc = DateTime.UtcNow;

                    await _paymentRepository.UpdateAsync(
                        payment,
                        cancellationToken);

                    await _paymentRepository.AddPaymentEventAsync(
                        payment,
                        "PaymentAdvice",
                        notification.ResponseCode,
                        cancellationToken);

                    await _unitOfWork.SaveChangesAsync(
                        cancellationToken);
                },
                cancellationToken);
        }

        public async Task ProcessTransactionStatusAsync(
            AcmeTransactionStatusDto notification,
            CancellationToken cancellationToken)
        {
            ValidateTransactionStatus(notification);

            var eventId = notification.TransactionUUID;

            await _unitOfWork.ExecuteInTransactionAsync(
                async () =>
                {
                    // Acme Switch provides a unique event UUID.
                    var alreadyProcessed =
                        await _notificationRepository
                            .ExistsAsync(
                                eventId,
                                cancellationToken);

                    if (alreadyProcessed)
                    {
                        return;
                    }

                    var payment =
                        await _paymentRepository
                            .GetByRetrievalReferenceNumberAsync(
                                notification.Rrn,
                                cancellationToken);

                    if (payment is null)
                    {
                        throw new InvalidOperationException(
                            $"Payment not found for RRN " +
                            $"{notification.Rrn}.");
                    }

                    var notificationRecord =
                        CreateNotificationRecord(
                            eventId,
                            payment.TransactionId,
                            notification.TransactionType,
                            notification.TxResultCode);

                    await _notificationRepository.AddAsync(
                        notificationRecord,
                        cancellationToken);

                    // Only apply successful Switch events.
                    if (notification.TxResultCode == "00" &&
                        notification.IsApproved)
                    {
                        ApplySwitchEvent(payment, notification);
                    }

                    payment.UpdatedAtUtc = DateTime.UtcNow;

                    await _paymentRepository.UpdateAsync(
                        payment,
                        cancellationToken);

                    await _paymentRepository.AddPaymentEventAsync(
                        payment,
                        notification.TransactionType,
                        notification.TxResultCode,
                        cancellationToken);

                    await _unitOfWork.SaveChangesAsync(
                        cancellationToken);
                },
                cancellationToken);
        }

        private static void ApplyPaymentAdvice(
            Payment payment,
            AcmePaymentAdviceDto notification)
        {
            // A payment can be declined even when the gateway
            // reports TransactionStatus = Success.
            // ResponseCode determines the acquirer outcome.

            if (notification.ResponseCode == "00")
            {
                payment.Status = PaymentStatus.Approved;
            }
            else if (notification.TransactionStatus == "Failure")
            {
                payment.Status = PaymentStatus.Declined;
            }

            payment.RetrievalReferenceNumber =
                notification.RetrievalReferenceNumber;

            payment.AcmeResponseCode =
                notification.ResponseCode;

            payment.AcmeResponseDescription =
                notification.ResponseDescription;

            payment.AuthCode = notification.AuthCode;
        }

        private static void ApplySwitchEvent(
            Payment payment,
            AcmeTransactionStatusDto notification)
        {
            switch (notification.TransactionType)
            {
                case "Reversal":
                    payment.Status = PaymentStatus.Reversed;
                    break;

                case "Refund":
                    payment.Status = PaymentStatus.Refunded;
                    break;

                default:
                    throw new InvalidOperationException(
                        $"Unsupported transaction type: " +
                        $"{notification.TransactionType}");
            }
        }

        private static PaymentNotification CreateNotificationRecord(
            string eventId,
            string transactionId,
            string notificationType,
            string resultCode)
        {
            return new PaymentNotification
            {
                Id = Guid.NewGuid(),
                ProviderEventId = eventId,
                TransactionId = transactionId,
                NotificationType = notificationType,
                ResultCode = resultCode,
                ReceivedAtUtc = DateTime.UtcNow
            };
        }

        private static string CreatePaymentAdviceEventId(
            AcmePaymentAdviceDto notification)
        {
            // Payment Advice does not provide a unique event UUID.
            // Use stable fields to identify duplicate deliveries.
            return string.Join(
                "|",
                notification.TransactionID,
                notification.RequestType,
                notification.TransactionStatus,
                notification.ResponseCode,
                notification.RetrievalReferenceNumber);
        }

        private static void ValidatePaymentAdvice(
            AcmePaymentAdviceDto notification)
        {
            ArgumentNullException.ThrowIfNull(notification);

            if (string.IsNullOrWhiteSpace(
                    notification.TransactionID))
            {
                throw new ArgumentException(
                    "TransactionID is required.");
            }

            if (string.IsNullOrWhiteSpace(
                    notification.RetrievalReferenceNumber))
            {
                throw new ArgumentException(
                    "RetrievalReferenceNumber is required.");
            }

            if (string.IsNullOrWhiteSpace(
                    notification.ResponseCode))
            {
                throw new ArgumentException(
                    "ResponseCode is required.");
            }
        }

        private static void ValidateTransactionStatus(
            AcmeTransactionStatusDto notification)
        {
            ArgumentNullException.ThrowIfNull(notification);

            if (string.IsNullOrWhiteSpace(
                    notification.TransactionUUID))
            {
                throw new ArgumentException(
                    "TransactionUUID is required.");
            }

            if (string.IsNullOrWhiteSpace(notification.Rrn))
            {
                throw new ArgumentException(
                    "RRN is required.");
            }

            if (notification.TransactionType is not
                ("Reversal" or "Refund"))
            {
                throw new ArgumentException(
                    "TransactionType must be Reversal or Refund.");
            }
        }
    }
}
