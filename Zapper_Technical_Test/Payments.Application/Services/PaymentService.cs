using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;


namespace Zapper_Technical_Test.Payments.Application.Services
{
    public sealed class PaymentService 
    {
        private readonly IPaymentRepository _paymentRepository;
        private readonly ICustomerRepository _customerRepository;
        private readonly ISubMerchantRepository _subMerchantRepository;
        private readonly IAcmePayService _acmePayService;

        public PaymentService(
            IPaymentRepository paymentRepository,
            ICustomerRepository customerRepository,
            ISubMerchantRepository subMerchantRepository,
            IAcmePayService acmePayService)
        {
            _paymentRepository = paymentRepository;
            _customerRepository = customerRepository;
            _subMerchantRepository = subMerchantRepository;
            _acmePayService = acmePayService;
        }

        public async Task<CreatePaymentResponseDto> CreatePaymentAsync(
            CreatePaymentRequestDto request,
            CancellationToken cancellationToken)
        {
            ValidateRequest(request);

            // 1. Check idempotency.
            var existingPayment =
                await _paymentRepository.GetByAppPaymentIdAsync(
                    request.AppPaymentId,
                    cancellationToken);

            if (existingPayment is not null)
            {
                return MapToResponse(existingPayment);
            }

            // 2. Load customer.
            var customer =
                await _customerRepository.GetByIdAsync(
                    request.CustomerId,
                    cancellationToken);

            if (customer is null)
            {
                throw new InvalidOperationException(
                    $"Customer '{request.CustomerId}' was not found.");
            }

            // 3. Load sub-merchant.
            var subMerchant =
                await _subMerchantRepository.GetByIdAsync(
                    request.SubMerchantId,
                    cancellationToken);

            if (subMerchant is null)
            {
                throw new InvalidOperationException(
                    $"Sub-merchant '{request.SubMerchantId}' was not found.");
            }

            // 4. Load the customer's stored card.
            var storedCard = customer.StoredCards.FirstOrDefault();

            if (storedCard is null)
            {
                throw new InvalidOperationException(
                    "The customer has no stored card.");
            }

            // 5. Create the local payment.
            var transactionId = Guid.NewGuid().ToString();

            var orderNumber = GenerateOrderNumber();

            var payment = new Payment
            {
                PaymentId = Guid.NewGuid(),
                AppPaymentId= Guid.TryParse(request.AppPaymentId, out var appPaymentId) ? appPaymentId : Guid.Empty, // made the Decision to Try pase this, as the GUID recived is in String Format, it could be corrupeted. 
                CustomerId = customer.Id,
                SubMerchantId = subMerchant.Id,
                StoredCardId = storedCard.Id,
                TransactionId = transactionId,
                OrderNumber = orderNumber,
                Amount = request.Amount,
                CurrencyCode = "ZAR",
                Status = PaymentStatus.Pending,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            await _paymentRepository.AddAsync(
                payment,
                cancellationToken);

            // 6. Build the Acme request from database records.
            var acmeRequest = BuildAcmeRequest(
                payment,
                customer,
                storedCard,
                subMerchant);

            // 7. Submit the payment.
            try
            {
                var acmeResponse =
                    await _acmePayService.SubmitPaymentAsync(
                        acmeRequest,
                        cancellationToken);

                // 8. Apply the Acme response.
                ApplyAcmeResponse(payment, acmeResponse);

                payment.UpdatedAtUtc = DateTime.UtcNow;

                await _paymentRepository.UpdateAsync(
                    payment,
                    cancellationToken);

                return MapToResponse(payment);
            }
            catch (AcmeTimeoutException)
            {
                // The request may have reached Acme.
                // Do not submit it again with a new TransactionID.

                payment.Status = PaymentStatus.Unknown;
                payment.UpdatedAtUtc = DateTime.UtcNow;

                await _paymentRepository.UpdateAsync(
                    payment,
                    cancellationToken);

                return MapToResponse(payment);
            }
        }

        private static void ValidateRequest(
            CreatePaymentRequestDto request)
        {
            if (request.CustomerId == Guid.Empty)
            {
                throw new ArgumentException(
                    "CustomerId is required.");
            }

            if (request.SubMerchantId == Guid.Empty)
            {
                throw new ArgumentException(
                    "SubMerchantId is required.");
            }

            if (request.Amount <= 0)
            {
                throw new ArgumentException(
                    "Amount must be greater than zero.");
            }

            if (string.IsNullOrWhiteSpace(request.AppPaymentId))
            {
                throw new ArgumentException(
                    "AppPaymentId is required.");
            }
        }

        private static AcmePaymentRequestDto BuildAcmeRequest(
            Payment payment,
            Customer customer,
            StoredCard storedCard,
            SubMerchant subMerchant)
        {
            return new AcmePaymentRequestDto
            {
                MessageHeader = new AcmeMessageHeaderDto
                {
                    MessageDateTime = DateTime.UtcNow,
                    MessageID = Guid.NewGuid().ToString(),
                    Channel = "App"
                },

                PaymentRequest = new AcmePaymentRequestBodyDto
                {
                    MerchantID = GetMerchantId(),
                    TransactionID = payment.TransactionId,
                    OrderNumber = payment.OrderNumber,
                    Amount = payment.Amount,
                    CurrencyCode = payment.CurrencyCode,
                    PaymentService = "CardNotPresent",

                    Card = new AcmeCardDto
                    {
                        Token = storedCard.AcmeToken
                    },

                    CardOnFileScenario = "CIT",

                    SubMerchantID = subMerchant.ZapperMerchantId,
                    MerchantCategoryCode =
                        subMerchant.MerchantCategoryCode,

                    CardAcceptorName =
                        BuildCardAcceptorName(subMerchant),

                    Email = customer.Email
                }
            };
        }

        private static void ApplyAcmeResponse(
            Payment payment,
            AcmePaymentResponseDto response)
        {
            var result = response.PaymentResponse;

            payment.TransactionId = result.TransactionID;
            payment.OrderNumber = result.OrderNumber;

            payment.AcmeResponseCode =
                result.ResponseDetail.Code;

            payment.AcmeResponseDescription =
                result.ResponseDetail.Description;

            // Acme response code "00" means approved.
            if (result.ResponseDetail.Code == "00")
            {
                payment.Status = PaymentStatus.Approved;
            }
            else if (result.TransactionStatus == "Processing")
            {
                payment.Status = PaymentStatus.Processing;
            }
            else
            {
                payment.Status = PaymentStatus.Declined;
            }
        }

        private static CreatePaymentResponseDto MapToResponse(
            Payment payment)
        {
            return new CreatePaymentResponseDto
            {
                PaymentId = payment.Id,
                AppPaymentId = payment.AppPaymentId,
                TransactionId = payment.TransactionId,
                Status = payment.Status.ToString()
            };
        }

        private static string GenerateOrderNumber()
        {
            // Assignment requires a unique order reference.
            // Use a database uniqueness constraint as well.
            return $"MR{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        }

        private static string GetMerchantId()
        {
            // Replace with configuration.
            throw new NotImplementedException(
                "Read MerchantID from configuration.");
        }

        private static string BuildCardAcceptorName(
            SubMerchant subMerchant)
        {
            // Acme requires a fixed 40-character field.
            var value =
                $"ZAP*{subMerchant.TradingName} " +
                $"{subMerchant.City} " +
                $"{subMerchant.Region}";

            return value.Length > 40
                ? value[..40]
                : value.PadRight(40);
        }
    }
}
