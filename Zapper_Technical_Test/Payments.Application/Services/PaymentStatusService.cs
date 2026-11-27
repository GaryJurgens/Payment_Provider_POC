using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Application.Services
{
    public sealed class PaymentStatusService : IPaymentStatusService

    {
        private readonly IPaymentRepository _paymentRepository;

        public PaymentStatusService(
            IPaymentRepository paymentRepository)
        {
            _paymentRepository = paymentRepository;
        }

        public async Task<PaymentStatusResponseDto?> GetStatusAsync(
            Guid paymentId,
            CancellationToken cancellationToken)
        {
            var payment =
                await _paymentRepository.GetByIdAsync(
                    paymentId,
                    cancellationToken);

            if (payment is null)
            {
                return null;
            }

            return MapToResponse(payment);
        }

        public async Task<PaymentStatusResponseDto?>
            GetStatusByAppPaymentIdAsync(
                string appPaymentId,
                CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(appPaymentId))
            {
                throw new ArgumentException(
                    "AppPaymentId is required.",
                    nameof(appPaymentId));
            }

            var payment =
                await _paymentRepository.GetByAppPaymentIdAsync(
                    appPaymentId,
                    cancellationToken);

            if (payment is null)
            {
                return null;
            }

            return MapToResponse(payment);
        }

        private static PaymentStatusResponseDto MapToResponse(
            Payment payment)
        {
            return new PaymentStatusResponseDto
            {
                PaymentId = payment.PaymentId,
                AppPaymentId = payment.AppPaymentId.ToString(),
                TransactionId = payment.TransactionId,
                Status = payment.Status.ToString(),
                Amount = payment.Amount,
                CurrencyCode = payment.CurrencyCode,
                CreatedAtUtc = payment.CreatedAtUtc,
                UpdatedAtUtc = payment.UpdatedAtUtc
            };
        }
    }
}
