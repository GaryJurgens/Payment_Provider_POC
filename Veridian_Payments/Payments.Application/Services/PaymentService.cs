using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using Veridian_Payments.Payments.Application.DTOS.Acme;
using Veridian_Payments.Payments.Application.DTOS.Payments;
using Veridian_Payments.Payments.Application.Exceptions;
using Veridian_Payments.Payments.Application.Interfaces;
using Veridian_Payments.Payments.Infrastructure.AcmePay;
using Veridian_Payments.Payments.Infrastructure.Domain;
using Veridian_Payments.Payments.Infrastructure.Domain.Entities;
using Veridian_Payments.Payments.Infrastructure.Repositories;

namespace Veridian_Payments.Payments.Application.Services
{
    public sealed class PaymentService : IPaymentService
    {
        private const int MaxRrnAttempts = 3;

        private readonly IPaymentRepository _paymentRepository;
        private readonly ICustomerRepository _customerRepository;
        private readonly ISubMerchantRepository _subMerchantRepository;
        private readonly IAcmePayService _acmePayService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly AcmePayOptions _options;
        private readonly ILogger<PaymentService> _logger;

        public PaymentService(
            IPaymentRepository paymentRepository,
            ICustomerRepository customerRepository,
            ISubMerchantRepository subMerchantRepository,
            IAcmePayService acmePayService,
            IUnitOfWork unitOfWork,
            IOptions<AcmePayOptions> options,
            ILogger<PaymentService> logger)
        {
            _logger = logger;
            _paymentRepository = paymentRepository;
            _customerRepository = customerRepository;
            _subMerchantRepository = subMerchantRepository;
            _acmePayService = acmePayService;
            _unitOfWork = unitOfWork;
            _options = options.Value;
        }

        public async Task<CreatePaymentResponseDto> CreatePaymentAsync(
            CreatePaymentRequestDto request,
            CancellationToken cancellationToken)
        {
            var appPaymentId = ValidateRequest(request);

            // 1. Idempotency: the same AppPaymentId returns the same payment.
            var existing = await _paymentRepository.GetByAppPaymentIdAsync(
                appPaymentId, cancellationToken);
            if (existing is not null)
            {
                _logger.LogInformation(
                    "Duplicate request for AppPaymentId {AppPaymentId}; returning payment {PaymentId} ({Status})",
                    appPaymentId, existing.PaymentId, existing.Status);
                return MapToResponse(existing);
            }

            // 2-4. Load customer, sub-merchant and stored card token.
            var customer = await _customerRepository.GetByIdAsync(request.CustomerId, cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Customer '{request.CustomerId}' was not found.");

            var subMerchant = await _subMerchantRepository.GetByIdAsync(request.SubMerchantId, cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Sub-merchant '{request.SubMerchantId}' was not found.");

            var storedCard = customer.StoredCards.FirstOrDefault()
                ?? throw new InvalidOperationException("The customer has no stored card.");

            // 5. Persist the payment BEFORE calling Acme, so a crash or timeout
            //    never loses the TransactionID that may already be at the acquirer.
            var (payment, created) = await CreateAndSavePaymentAsync(
                appPaymentId, request, customer, subMerchant, storedCard, cancellationToken);

            if (!created)
            {
                // A concurrent duplicate request created it and is the one submitting it to Acme.
                _logger.LogInformation(
                    "Concurrent duplicate for AppPaymentId {AppPaymentId}; payment {PaymentId} is {Status}",
                    appPaymentId, payment.PaymentId, payment.Status);
                return MapToResponse(payment);
            }

            // 6-7. Build and submit the Acme request.
            var acmeRequest = BuildAcmeRequest(payment, customer, storedCard, subMerchant, request.Channel);

            _logger.LogInformation(
                "Submitting payment {PaymentId} to Acme: TransactionID {TransactionId}, RRN {Rrn}, amount {Amount} {Currency}",
                payment.PaymentId, payment.AcmeTransactionId, payment.RetrievalReferenceNumber,
                payment.Amount, payment.CurrencyCode);

            try
            {
                using var _ = AcmeAuditScope.Begin(payment.PaymentId);
                var acmeResponse = await _acmePayService.SubmitPaymentAsync(
                    acmeRequest, cancellationToken);

                ApplyAcmeResponse(payment, acmeResponse);
            }
            catch (AcmeTimeoutException ex)
            {
                // Uncertain outcome: keep the same TransactionID; resolve via RTTQ / callbacks.
                _logger.LogWarning(ex,
                    "Acme timed out for payment {PaymentId} (TransactionID {TransactionId}); outcome unknown",
                    payment.PaymentId, payment.AcmeTransactionId);
                return await MarkUnknownAsync(payment);
            }
            catch (OperationCanceledException ex)
            {
                // Caller disconnected or host shutdown forced cancellation while Acme call was in flight.
                // Because the request may have reached Acme, mark Unknown using a bounded persistence token.
                _logger.LogWarning(ex,
                    "Payment {PaymentId} (TransactionID {TransactionId}) was cancelled while awaiting Acme; outcome unknown",
                    payment.PaymentId, payment.AcmeTransactionId);
                return await MarkUnknownAsync(payment);
            }
            catch (AcmeCircuitOpenException ex)
            {
                // Failed fast: the request was never sent, so the outcome is certain.
                _logger.LogError(
                    "Acme circuit is open; payment {PaymentId} not submitted (retry in {Seconds:F0}s)",
                    payment.PaymentId, ex.RetryAfter.TotalSeconds);
                return await RejectAsync(payment, "E50", "Acme is unavailable (circuit open)");
            }
            catch (AcmeApiException ex) when ((int)ex.StatusCode >= 500)
            {
                _logger.LogWarning(ex,
                    "Acme gateway error {Status} for payment {PaymentId}; outcome unknown",
                    (int)ex.StatusCode, payment.PaymentId);
                return await MarkUnknownAsync(payment);
            }
            catch (AcmeApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                // E09: the RRN is already used at Acme. The submitted attempt was NOT processed.
                _logger.LogError(ex,
                    "Acme reports RRN {Rrn} already in use (payment {PaymentId}): {Body}",
                    payment.RetrievalReferenceNumber, payment.PaymentId, ex.ResponseBody);
                return await RejectAsync(payment, "E09", "Retrieval Reference Number already in use");
            }
            catch (AcmeApiException ex)
            {
                // 400/401/429 etc.: Acme did not process it, so nothing was authorised.
                // (429 was already retried with Retry-After by the HTTP handler.)
                var code = ex.StatusCode == HttpStatusCode.TooManyRequests
                    ? "E29"
                    : $"HTTP_{(int)ex.StatusCode}";
                _logger.LogError(ex,
                    "Acme rejected payment {PaymentId} with HTTP {Status}: {Body}",
                    payment.PaymentId, (int)ex.StatusCode, ex.ResponseBody);
                return await RejectAsync(payment, code, ex.Message);
            }

            // 8. Record the Acme response. Acme has already answered, so use a bounded non-abortable
            //    persistence token (5s) so client disconnect / shutdown does not drop the commit;
            //    if DB persistence still fails, the payment stays Pending/Processing for the reconciler.
            try
            {
                using var persistCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var previous = payment.Status;
                var stillProcessing = payment.Status == PaymentStatus.Processing;
                var changed = stillProcessing
                    || ApplyOutcome(payment, payment.AcmeResponseCode == "00");
                await SaveEventAsync(
                    payment,
                    changed ? PaymentEventTypes.AcmeResponse : PaymentEventTypes.AcmeResponse + PaymentEventTypes.IgnoredSuffix,
                    previous,
                    persistCts.Token);

                if (!changed)
                {
                    _logger.LogWarning(
                        "Acme response for payment {PaymentId} ignored; payment is already {Status}",
                        payment.PaymentId, payment.Status);
                }

                _logger.LogInformation(
                    "Payment {PaymentId} is {Status} (Acme code {Code})",
                    payment.PaymentId, payment.Status, payment.AcmeResponseCode);

                return MapToResponse(payment);
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex,
                    "Failed to record Acme result for payment {PaymentId} (TransactionID {TransactionId}, code {Code}); reconciler will resolve it",
                    payment.PaymentId, payment.AcmeTransactionId, payment.AcmeResponseCode);
                _unitOfWork.ClearTracking();
                return MapToResponse(payment, "Payment outcome is unknown and will be confirmed.");
            }
        }

        private async Task<CreatePaymentResponseDto> MarkUnknownAsync(Payment payment)
        {
            try
            {
                using var persistCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await MarkAsync(payment, PaymentStatus.Unknown, PaymentEventTypes.AcmeTimeout, persistCts.Token);
            }
            catch (Exception ex)
            {
                // Still Pending in the database; the reconciler also picks up stale Pending payments.
                _logger.LogError(ex, "Could not mark payment {PaymentId} as Unknown", payment.PaymentId);
                _unitOfWork.ClearTracking();
            }

            return MapToResponse(payment, "Payment outcome is unknown and will be confirmed.");
        }

        private async Task<CreatePaymentResponseDto> RejectAsync(
            Payment payment, string code, string description)
        {
            payment.AcmeResponseCode = code;
            payment.AcmeResponseDescription = description;

            try
            {
                using var persistCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await MarkAsync(payment, PaymentStatus.Declined, PaymentEventTypes.AcmeResponse, persistCts.Token);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not record rejection of payment {PaymentId}", payment.PaymentId);
                _unitOfWork.ClearTracking();
            }

            return MapToResponse(payment);
        }

        // ---- helpers -------------------------------------------------------

        private async Task<(Payment Payment, bool Created)> CreateAndSavePaymentAsync(
            Guid appPaymentId,
            CreatePaymentRequestDto request,
            Customer customer,
            SubMerchant subMerchant,
            StoredCard storedCard,
            CancellationToken cancellationToken)
        {
            for (var attempt = 1; ; attempt++)
            {
                var now = DateTime.UtcNow;
                var rrn = GenerateRrn();

                var payment = new Payment
                {
                    PaymentId = Medo.Uuid7.NewGuid(),
                    AppPaymentId = appPaymentId,
                    CustomerId = customer.CustomerId,
                    SubMerchantId = subMerchant.SubMerchantId,
                    StoredCardId = storedCard.StoredCardId,
                    AcmeTransactionId = Medo.Uuid7.NewGuid(),
                    OrderNumber = rrn,
                    RetrievalReferenceNumber = rrn,
                    Amount = request.Amount,
                    CurrencyCode = "ZAR",
                    Status = PaymentStatus.Pending,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                await _paymentRepository.AddAsync(payment, cancellationToken);
                await _paymentRepository.AddPaymentEventAsync(
                    PaymentEventFactory.Create(
                        payment, PaymentEventTypes.PaymentCreated, PaymentStatus.Pending, payment.Amount),
                    cancellationToken);

                try
                {
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                    return (payment, true);
                }
                catch (DbUpdateException)
                {
                    // Unique AppPaymentId violated by a concurrent request, or RRN collision.
                    // The failed entity graph must be discarded before reading again.
                    _unitOfWork.ClearTracking();

                    var winner = await _paymentRepository.GetByAppPaymentIdAsync(
                        appPaymentId, cancellationToken);
                    if (winner is not null)
                    {
                        return (winner, false);
                    }

                    if (attempt >= MaxRrnAttempts)
                    {
                        throw;
                    }
                }
            }
        }

        private async Task MarkAsync(
            Payment payment,
            PaymentStatus status,
            string eventType,
            CancellationToken cancellationToken)
        {
            var previous = payment.Status;
            var changed = payment.TryTransition(status);
            await SaveEventAsync(
                payment,
                changed ? eventType : eventType + PaymentEventTypes.IgnoredSuffix,
                previous,
                cancellationToken);
        }

        private async Task SaveEventAsync(
            Payment payment,
            string eventType,
            PaymentStatus previous,
            CancellationToken cancellationToken)
        {
            var eventAmount = payment.Status == PaymentStatus.Approved
                ? (payment.AuthorisedAmount ?? payment.Amount)
                : payment.Amount;

            await _paymentRepository.AddPaymentEventAsync(
                PaymentEventFactory.Create(payment, eventType, previous, eventAmount),
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        private static bool ApplyOutcome(Payment payment, bool approved)
        {
            // Never regress: a Payment Advice may already have moved the payment on, and a
            // Declined payment can never become Approved (see PaymentRules).
            var target = approved ? PaymentStatus.Approved : PaymentStatus.Declined;
            var changed = payment.TryTransition(target);
            if (changed && approved)
            {
                payment.AuthorisedAmount ??= payment.Amount;
            }
            return changed;
        }

        private static void ApplyAcmeResponse(Payment payment, AcmePaymentResponseDto response)
        {
            var result = response.PaymentResponse;

            payment.AcmeResponseCode = result.ResponseDetail.Code;
            payment.AcmeResponseDescription = result.ResponseDetail.Description;
            payment.AcmeAuthCode = result.AuthCode;
            payment.AcmeReconId = result.ReconID;
            payment.AuthorisedAmount = result.AuthAmount;

            // ResponseDetail.Code "00" means approved; TransactionStatus alone does not.
            if (result.ResponseDetail.Code != "00" &&
                string.Equals(result.TransactionStatus, "Processing", StringComparison.OrdinalIgnoreCase))
            {
                // Final outcome will arrive via Payment Advice / RTTQ.
                payment.TryTransition(PaymentStatus.Processing);
            }
        }

        private static Guid ValidateRequest(CreatePaymentRequestDto request)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (request.CustomerId == Guid.Empty)
                throw new ArgumentException("CustomerId is required.");

            if (request.SubMerchantId == Guid.Empty)
                throw new ArgumentException("SubMerchantId is required.");

            if (request.Amount <= 0)
                throw new ArgumentException("Amount must be greater than zero.");

            if (!Guid.TryParse(request.AppPaymentId, out var appPaymentId) || appPaymentId == Guid.Empty)
                throw new ArgumentException("AppPaymentId must be a valid GUID.");

            if (!string.IsNullOrWhiteSpace(request.Channel) &&
                request.Channel.Trim() is not ("App" or "Web" or "POS"))
            {
                throw new ArgumentException("Channel must be App, Web, or POS.");
            }

            return appPaymentId;
        }

        private AcmePaymentRequestDto BuildAcmeRequest(
            Payment payment,
            Customer customer,
            StoredCard storedCard,
            SubMerchant subMerchant,
            string? channel = null)
        {
            var resolvedChannel = string.IsNullOrWhiteSpace(channel) ? "App" : channel.Trim();
            if (resolvedChannel is not ("App" or "Web" or "POS"))
                throw new ArgumentException("Channel must be App, Web, or POS.");

            return new AcmePaymentRequestDto
            {
                MessageHeader = new AcmeMessageHeaderDto
                {
                    MessageDateTime = AcmeTime.NowSast(),
                    MessageID = Medo.Uuid7.NewGuid().ToString(),
                    Channel = resolvedChannel
                },
                PaymentRequest = new AcmePaymentRequestBodyDto
                {
                    MerchantID = _options.MerchantId,
                    TransactionID = payment.AcmeTransactionId.ToString(),
                    OrderNumber = payment.OrderNumber,
                    Amount = payment.Amount,
                    CurrencyCode = payment.CurrencyCode,
                    PaymentService = "CardNotPresent",
                    Card = new AcmeCardDto { Token = storedCard.AcmeToken },
                    CardOnFileScenario = "CIT",
                    SubMerchantID = subMerchant.PlatformMerchantId,
                    MerchantCategoryCode = subMerchant.MerchantCategoryCode,
                    CardAcceptorName = BuildCardAcceptorName(subMerchant),
                    Email = customer.Email
                }
            };
        }

        /// <summary>
        /// Acme spec CardAcceptorName, 40 chars: positions 1-23 "VRD*" + sub-merchant name
        /// (FNB: asterisk at position 4), 24-36 city, 37-38 region, 39-40 country.
        /// </summary>
        public static string BuildCardAcceptorName(SubMerchant subMerchant)
        {
            return Fit($"VRD*{subMerchant.TradingName}".ToUpperInvariant(), 23)
                 + Fit(subMerchant.City.ToUpperInvariant(), 13)
                 + Fit(subMerchant.Region.ToUpperInvariant(), 2)
                 + Fit(subMerchant.Country.ToUpperInvariant(), 2);
        }

        private static string Fit(string? value, int width)
        {
            var text = (value ?? string.Empty).Trim();
            return text.Length >= width ? text[..width] : text.PadRight(width);
        }

        /// <summary>12-digit RRN; uniqueness is enforced by a unique database index.</summary>
        private static string GenerateRrn() =>
            Random.Shared.NextInt64(100_000_000_000L, 1_000_000_000_000L).ToString();

        private static CreatePaymentResponseDto MapToResponse(Payment payment, string? message = null) =>
            new()
            {
                PaymentId = payment.PaymentId,
                AppPaymentId = payment.AppPaymentId.ToString(),
                TransactionId = payment.AcmeTransactionId.ToString(),
                Status = payment.Status.ToString(),
                Message = message
            };
    }
}
