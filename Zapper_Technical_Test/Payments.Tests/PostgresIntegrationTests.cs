using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zapper_Technical_Test.Payments.Application.DTOS.Notifications;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Payments.Tests;

/// <summary>
/// Services + repositories + EF Core against a real PostgreSQL schema (see <see cref="PostgresFixture"/>).
/// Only Acme is faked.
/// </summary>
public class PostgresIntegrationTests : IClassFixture<PostgresFixture>
{
    private readonly PostgresFixture _fx;

    public PostgresIntegrationTests(PostgresFixture fx) => _fx = fx;

    // ---- helpers --------------------------------------------------------

    private static CreatePaymentRequestDto Request(Guid customer, Guid merchant, long amount = 1999, Guid? appPaymentId = null) =>
        new()
        {
            CustomerId = customer,
            SubMerchantId = merchant,
            Amount = amount,
            AppPaymentId = (appPaymentId ?? Guid.NewGuid()).ToString()
        };

    private async Task<CreatePaymentResponseDto> CreateAsync(
        CreatePaymentRequestDto request, Action<FakeAcme>? configure = null)
    {
        await using var scope = _fx.NewScope(configure);
        return await scope.ServiceProvider.GetRequiredService<IPaymentService>()
            .CreatePaymentAsync(request, CancellationToken.None);
    }

    private Task<Payment> LoadAsync(Guid paymentId) =>
        _fx.QueryAsync(db => db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId));

    private async Task AdviceAsync(Payment p, string code, string raw = "{}")
    {
        await using var scope = _fx.NewScope();
        await scope.ServiceProvider.GetRequiredService<IPaymentNotificationService>().ProcessPaymentAdviceAsync(
            new AcmePaymentAdviceDto
            {
                RequestType = "Payment",
                TransactionID = p.AcmeTransactionId.ToString(),
                RetrievalReferenceNumber = p.RetrievalReferenceNumber,
                OrderNumber = p.OrderNumber,
                SystemsTraceAuditNumber = "7543",
                Amount = p.Amount,
                CurrencyCode = "ZAR",
                TransactionStatus = "Success",
                ResponseCode = code,
                AuthCode = code == "00" ? "654321" : null,
                ReconID = "MR9",
                CommProtocol = "REST",
                TransactionDateTime = AcmeTime.NowSast()
            },
            CancellationToken.None, raw);
    }

    private async Task SwitchAsync(Payment p, string type, long amount, string? uuid = null)
    {
        await using var scope = _fx.NewScope();
        await scope.ServiceProvider.GetRequiredService<IPaymentNotificationService>().ProcessTransactionStatusAsync(
            new AcmeTransactionStatusDto
            {
                TransactionUUID = uuid ?? Guid.NewGuid().ToString(),
                TransactionType = type,
                TransactionDateTime = AcmeTime.NowSast(),
                Rrn = p.RetrievalReferenceNumber,
                TransactionAmount = amount,
                CurrencyCode = "ZAR",
                TxResultCode = "00",
                IsApproved = true
            },
            CancellationToken.None);
    }

    private static void Timeout(FakeAcme acme) =>
        acme.OnSubmit = _ => throw new AcmeTimeoutException("simulated timeout");

    // ---- payment flow ---------------------------------------------------

    [Fact]
    public async Task Approved_payment_is_stored_with_its_event_trail()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();

        var response = await CreateAsync(Request(customer, merchant));
        var payment = await LoadAsync(response.PaymentId);

        Assert.Equal("Approved", response.Status);
        Assert.Equal(PaymentStatus.Approved, payment.Status);
        Assert.Equal("123456", payment.AcmeAuthCode);
        Assert.Equal(12, payment.RetrievalReferenceNumber.Length);

        var events = await _fx.QueryAsync(db => db.PaymentEvents.Where(e => e.PaymentId == payment.PaymentId)
            .Select(e => e.EventType).ToListAsync());
        Assert.Contains(PaymentEventTypes.PaymentCreated, events);
        Assert.Contains(PaymentEventTypes.AcmeResponse, events);
    }

    [Fact]
    public async Task Declined_payment_is_stored_as_declined()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();

        var response = await CreateAsync(Request(customer, merchant),
            a => a.OnSubmit = r => FakeAcme.Respond(r, "51"));

        Assert.Equal("Declined", response.Status);
        Assert.Equal("51", (await LoadAsync(response.PaymentId)).AcmeResponseCode);
    }

    [Fact]
    public async Task Same_app_payment_id_twice_returns_the_same_payment_and_calls_acme_once()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();
        var request = Request(customer, merchant);
        var calls = 0;

        var first = await CreateAsync(request, a => a.OnSubmit = r => { calls++; return FakeAcme.Respond(r, "00"); });
        var second = await CreateAsync(request, a => a.OnSubmit = r => { calls++; return FakeAcme.Respond(r, "00"); });

        Assert.Equal(first.PaymentId, second.PaymentId);
        Assert.Equal(first.TransactionId, second.TransactionId);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Concurrent_duplicate_requests_create_exactly_one_payment_and_one_acme_call()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();
        var request = Request(customer, merchant);
        var calls = 0;

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            Task.Run(() => CreateAsync(request, a => a.OnSubmit = r =>
            {
                Interlocked.Increment(ref calls);
                Thread.Sleep(150);
                return FakeAcme.Respond(r, "00");
            }))));

        var appId = Guid.Parse(request.AppPaymentId);
        var rows = await _fx.QueryAsync(db => db.Payments.CountAsync(p => p.AppPaymentId == appId));

        Assert.Equal(1, rows);
        Assert.Single(results.Select(r => r.PaymentId).Distinct());
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Timeout_leaves_payment_unknown_and_status_query_resolves_it_via_rttq()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();

        var response = await CreateAsync(Request(customer, merchant), Timeout);
        Assert.Equal("Unknown", response.Status);

        var payment = await LoadAsync(response.PaymentId);
        Assert.Equal(PaymentStatus.Unknown, payment.Status);

        // Acme did process it; RTTQ is asked with the ORIGINAL TransactionID.
        await using var scope = _fx.NewScope(a => a.OnQuery = txId =>
        {
            Assert.Equal(payment.AcmeTransactionId.ToString(), txId);
            return new AcmeRttqResponseDtoBuilder().Approved(txId, payment.OrderNumber, payment.Amount);
        });
        var status = await scope.ServiceProvider.GetRequiredService<IPaymentStatusService>()
            .GetStatusAsync(payment.PaymentId, CancellationToken.None);

        Assert.Equal("Approved", status!.Status);
        Assert.Equal(PaymentStatus.Approved, (await LoadAsync(payment.PaymentId)).Status);
    }

    [Fact]
    public async Task Stale_payment_unknown_to_acme_is_closed_as_declined_by_the_reconciler()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();
        var response = await CreateAsync(Request(customer, merchant), Timeout);

        // Age it past the stale + not-found grace windows.
        await _fx.QueryAsync(async db =>
        {
            await db.Payments.Where(p => p.PaymentId == response.PaymentId).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.CreatedAtUtc, DateTime.UtcNow.AddMinutes(-30))
                .SetProperty(p => p.UpdatedAtUtc, DateTime.UtcNow.AddMinutes(-30)));
            return 0;
        });

        await using var scope = _fx.NewScope(a => a.OnQuery = _ => null); // Acme: 404
        var changed = await scope.ServiceProvider.GetRequiredService<IPaymentReconciliationService>()
            .ReconcileStaleAsync(CancellationToken.None);

        Assert.True(changed >= 1);
        Assert.Equal(PaymentStatus.Declined, (await LoadAsync(response.PaymentId)).Status);
    }

    // ---- notifications --------------------------------------------------

    [Fact]
    public async Task Duplicate_advice_is_processed_once()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();
        var payment = await LoadAsync((await CreateAsync(Request(customer, merchant), Timeout)).PaymentId);

        await AdviceAsync(payment, "00");
        await AdviceAsync(payment, "00");
        await AdviceAsync(payment, "00");

        var notifications = await _fx.QueryAsync(db => db.Notifications.CountAsync(n => n.PaymentId == payment.PaymentId));
        var approvals = await _fx.QueryAsync(db => db.PaymentEvents.CountAsync(e =>
            e.PaymentId == payment.PaymentId && e.NewStatus == PaymentStatus.Approved && e.PreviousStatus != PaymentStatus.Approved));

        Assert.Equal(1, notifications);
        Assert.Equal(1, approvals);
        Assert.Equal(PaymentStatus.Approved, (await LoadAsync(payment.PaymentId)).Status);
    }

    [Fact]
    public async Task Declined_payment_is_never_approved_by_a_late_advice()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();
        var payment = await LoadAsync((await CreateAsync(Request(customer, merchant),
            a => a.OnSubmit = r => FakeAcme.Respond(r, "05"))).PaymentId);

        await AdviceAsync(payment, "00");

        Assert.Equal(PaymentStatus.Declined, (await LoadAsync(payment.PaymentId)).Status);
        var ignored = await _fx.QueryAsync(db => db.PaymentEvents.AnyAsync(e =>
            e.PaymentId == payment.PaymentId && e.EventType == PaymentEventTypes.PaymentAdvice + PaymentEventTypes.IgnoredSuffix));
        Assert.True(ignored);
    }

    [Fact]
    public async Task Reversal_arriving_before_the_approval_advice_wins()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();
        var payment = await LoadAsync((await CreateAsync(Request(customer, merchant), Timeout)).PaymentId);

        await SwitchAsync(payment, "Reversal", payment.Amount); // out of order: reversal first
        await AdviceAsync(payment, "00");                       // late approval

        Assert.Equal(PaymentStatus.Reversed, (await LoadAsync(payment.PaymentId)).Status);
    }

    [Fact]
    public async Task Duplicate_switch_events_are_applied_once_and_partial_refunds_accumulate()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();
        var payment = await LoadAsync((await CreateAsync(Request(customer, merchant, 1000))).PaymentId);

        var uuid = Guid.NewGuid().ToString();
        await SwitchAsync(payment, "Refund", 300, uuid);
        await SwitchAsync(payment, "Refund", 300, uuid);   // duplicate delivery
        await SwitchAsync(payment, "Refund", 200);         // a different partial refund

        var after = await LoadAsync(payment.PaymentId);
        Assert.Equal(500, after.RefundedAmount);
        Assert.Equal(PaymentStatus.PartiallyRefunded, after.Status);
        Assert.Equal(1000, after.Amount);

        await SwitchAsync(payment, "Refund", 500);
        Assert.Equal(PaymentStatus.Refunded, (await LoadAsync(payment.PaymentId)).Status);

        // A reversal after a full refund must not change anything.
        await SwitchAsync(payment, "Reversal", 1000);
        Assert.Equal(PaymentStatus.Refunded, (await LoadAsync(payment.PaymentId)).Status);
    }

    // ---- daily summary --------------------------------------------------

    [Fact]
    public async Task Daily_summary_groups_by_merchant_and_counts_each_outcome()
    {
        if (!_fx.Available) return;
        var (customer, merchant) = await _fx.SeedAsync();

        var approved1 = await CreateAsync(Request(customer, merchant, 1000));
        var approved2 = await CreateAsync(Request(customer, merchant, 2000));
        var approved3 = await CreateAsync(Request(customer, merchant, 4000));
        await CreateAsync(Request(customer, merchant, 500), a => a.OnSubmit = r => FakeAcme.Respond(r, "51"));

        await SwitchAsync(await LoadAsync(approved1.PaymentId), "Reversal", 1000);
        await SwitchAsync(await LoadAsync(approved2.PaymentId), "Refund", 700);
        await SwitchAsync(await LoadAsync(approved3.PaymentId), "Refund", 100);

        await using var scope = _fx.NewScope();
        var summary = await scope.ServiceProvider.GetRequiredService<IDailyPaymentSummaryService>()
            .GetSummaryAsync(DateOnly.FromDateTime(DateTime.UtcNow), CancellationToken.None);

        var item = Assert.Single(summary.Items, i => i.SubMerchantId == merchant);
        Assert.Equal(3, item.ApprovedCount);
        Assert.Equal(7000, item.ApprovedTotal);
        Assert.Equal(1, item.DeclinedCount);
        Assert.Equal(500, item.DeclinedTotal);
        Assert.Equal(1, item.ReversalCount);
        Assert.Equal(1000, item.ReversalTotal);
        Assert.Equal(2, item.RefundCount);
        Assert.Equal(800, item.RefundTotal);
        Assert.Equal("ZAR", item.CurrencyCode);
    }
}

/// <summary>Builds the RTTQ envelope for tests.</summary>
internal sealed class AcmeRttqResponseDtoBuilder
{
    public Zapper_Technical_Test.Payments.Application.DTOS.Acme.AcmeRttqResponseDto Approved(
        string transactionId, string orderNumber, long amount) =>
        new()
        {
            PaymentResponse = FakeAcme.Body(transactionId, orderNumber, amount, "00")
        };
}
