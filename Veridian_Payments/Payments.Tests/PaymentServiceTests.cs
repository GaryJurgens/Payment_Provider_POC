using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Veridian_Payments.Payments.Application.DTOS.Acme;
using Veridian_Payments.Payments.Application.DTOS.Payments;
using Veridian_Payments.Payments.Application.Exceptions;
using Veridian_Payments.Payments.Application.Interfaces;
using Veridian_Payments.Payments.Application.Services;
using Veridian_Payments.Payments.Infrastructure.AcmePay;
using Veridian_Payments.Payments.Infrastructure.Domain;
using Veridian_Payments.Payments.Infrastructure.Domain.Entities;
using Veridian_Payments.Payments.Infrastructure.Repositories;

namespace Payments.Tests;

public class PaymentServiceTests
{
    private readonly Mock<IPaymentRepository> _payments = new();
    private readonly Mock<ICustomerRepository> _customers = new();
    private readonly Mock<ISubMerchantRepository> _subMerchants = new();
    private readonly Mock<IAcmePayService> _acme = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly IOptions<AcmePayOptions> _options = Options.Create(new AcmePayOptions
    {
        MerchantId = "8B67BF88-BB8D-4EB5-ADFC-0F5C97C7ED67",
        ApiKey = "sk_test_123"
    });

    private PaymentService CreateSut() => new(
        _payments.Object,
        _customers.Object,
        _subMerchants.Object,
        _acme.Object,
        _uow.Object,
        _options,
        NullLogger<PaymentService>.Instance);

    private static (Customer customer, SubMerchant merchant) CreateValidMasterData()
    {
        var customerId = Guid.NewGuid();
        var customer = new Customer
        {
            CustomerId = customerId,
            Email = "alice@example.com",
            StoredCards =
            [
                new StoredCard
                {
                    StoredCardId = Guid.NewGuid(),
                    CustomerId = customerId,
                    AcmeToken = "4f2a8c9e1b7d3560"
                }
            ]
        };

        var merchant = new SubMerchant
        {
            SubMerchantId = Guid.NewGuid(),
            PlatformMerchantId = "VRD0004182",
            TradingName = "CAFE DEL SOL",
            City = "CAPE TOWN",
            Region = "WC",
            Country = "ZA",
            MerchantCategoryCode = "5812"
        };

        return (customer, merchant);
    }

    private void SetupValidLookups(Customer customer, SubMerchant merchant)
    {
        _payments.Setup(r => r.GetByAppPaymentIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment?)null);
        _customers.Setup(r => r.GetByIdAsync(customer.CustomerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customer);
        _subMerchants.Setup(r => r.GetByIdAsync(merchant.SubMerchantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(merchant);
    }

    [Fact]
    public async Task CreatePaymentAsync_Approved_PersistsApprovedPayment()
    {
        var (customer, merchant) = CreateValidMasterData();
        SetupValidLookups(customer, merchant);

        _acme.Setup(a => a.SubmitPaymentAsync(It.IsAny<AcmePaymentRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AcmePaymentResponseDto
            {
                MessageHeader = new AcmeMessageHeaderDto { MessageID = Guid.NewGuid().ToString(), MessageDateTime = AcmeTime.NowSast(), Channel = "App" },
                PaymentResponse = new AcmePaymentResponseBodyDto
                {
                    TransactionID = "tx-1",
                    OrderNumber = "MR43851259",
                    ReconID = "MR747891457",
                    RetrievalReferenceNumber = "MR43851259",
                    AuthCode = "238699",
                    TransactionStatus = "Success",
                    AuthAmount = 1999,
                    ResponseDetail = new AcmeResponseDetailDto { Source = "Acquirer", Code = "00", Description = "Approved", ClientMessage = "Approved." }
                }
            });

        var sut = CreateSut();
        var result = await sut.CreatePaymentAsync(new CreatePaymentRequestDto
        {
            AppPaymentId = Guid.NewGuid().ToString(),
            CustomerId = customer.CustomerId,
            SubMerchantId = merchant.SubMerchantId,
            Amount = 1999
        }, CancellationToken.None);

        Assert.Equal(PaymentStatus.Approved.ToString(), result.Status);
        _payments.Verify(r => r.AddAsync(It.Is<Payment>(p => p.Status == PaymentStatus.Approved), It.IsAny<CancellationToken>()), Times.Once);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task CreatePaymentAsync_Declined_PersistsDeclinedPayment()
    {
        var (customer, merchant) = CreateValidMasterData();
        SetupValidLookups(customer, merchant);

        _acme.Setup(a => a.SubmitPaymentAsync(It.IsAny<AcmePaymentRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AcmePaymentResponseDto
            {
                MessageHeader = new AcmeMessageHeaderDto { MessageID = Guid.NewGuid().ToString(), MessageDateTime = AcmeTime.NowSast(), Channel = "App" },
                PaymentResponse = new AcmePaymentResponseBodyDto
                {
                    TransactionID = "tx-2",
                    OrderNumber = "MR43851260",
                    RetrievalReferenceNumber = "MR43851260",
                    TransactionStatus = "Success",
                    ResponseDetail = new AcmeResponseDetailDto { Source = "Acquirer", Code = "05", Description = "Do not honour", ClientMessage = "Your bank declined this payment." }
                }
            });

        var sut = CreateSut();
        var result = await sut.CreatePaymentAsync(new CreatePaymentRequestDto
        {
            AppPaymentId = Guid.NewGuid().ToString(),
            CustomerId = customer.CustomerId,
            SubMerchantId = merchant.SubMerchantId,
            Amount = 1999
        }, CancellationToken.None);

        Assert.Equal(PaymentStatus.Declined.ToString(), result.Status);
    }

    [Fact]
    public async Task CreatePaymentAsync_DuplicateAppPaymentId_ReturnsExistingWithoutCallingAcme()
    {
        var appPaymentId = Guid.NewGuid();
        var existing = new Payment
        {
            PaymentId = Guid.NewGuid(),
            AppPaymentId = appPaymentId,
            OrderNumber = "MR0000000001",
            RetrievalReferenceNumber = "MR0000000001",
            AcmeTransactionId = Guid.NewGuid(),
            Amount = 2500,
            CurrencyCode = "ZAR",
            Status = PaymentStatus.Approved
        };

        _payments.Setup(r => r.GetByAppPaymentIdAsync(appPaymentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        var sut = CreateSut();
        var result = await sut.CreatePaymentAsync(new CreatePaymentRequestDto
        {
            AppPaymentId = appPaymentId.ToString(),
            CustomerId = Guid.NewGuid(),
            SubMerchantId = Guid.NewGuid(),
            Amount = 2500
        }, CancellationToken.None);

        Assert.Equal(existing.PaymentId, result.PaymentId);
        Assert.Equal(PaymentStatus.Approved.ToString(), result.Status);
        _acme.Verify(a => a.SubmitPaymentAsync(It.IsAny<AcmePaymentRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreatePaymentAsync_Timeout_LeavesPaymentInUnknownState()
    {
        var (customer, merchant) = CreateValidMasterData();
        SetupValidLookups(customer, merchant);

        _acme.Setup(a => a.SubmitPaymentAsync(It.IsAny<AcmePaymentRequestDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AcmeTimeoutException("Timed out"));

        var sut = CreateSut();
        var result = await sut.CreatePaymentAsync(new CreatePaymentRequestDto
        {
            AppPaymentId = Guid.NewGuid().ToString(),
            CustomerId = customer.CustomerId,
            SubMerchantId = merchant.SubMerchantId,
            Amount = 1999
        }, CancellationToken.None);

        Assert.Equal(PaymentStatus.Unknown.ToString(), result.Status);
        _payments.Verify(r => r.AddAsync(It.Is<Payment>(p => p.Status == PaymentStatus.Unknown), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreatePaymentAsync_InvalidChannel_RejectsBeforePersistingOrSubmitting()
    {
        var sut = CreateSut();

        await Assert.ThrowsAsync<ArgumentException>(() => sut.CreatePaymentAsync(
            new CreatePaymentRequestDto
            {
                AppPaymentId = Guid.NewGuid().ToString(),
                CustomerId = Guid.NewGuid(),
                SubMerchantId = Guid.NewGuid(),
                Amount = 1999,
                Channel = "Mobile"
            },
            CancellationToken.None));

        _payments.Verify(
            r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _acme.Verify(
            a => a.SubmitPaymentAsync(It.IsAny<AcmePaymentRequestDto>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _uow.Verify(
            u => u.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
