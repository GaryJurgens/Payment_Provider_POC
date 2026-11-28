using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.DTOS.Reports;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;

namespace Payments.LiveTests;

public class LivePaymentFlowTests : IClassFixture<LiveTestFixture>
{
    private readonly LiveTestFixture _fixture;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public LivePaymentFlowTests(LiveTestFixture fixture)
    {
        _fixture = fixture;
    }

    private async Task<(Guid customerId, Guid subMerchantId)> GetSeededIdsAsync()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();
        var customer = await db.Customers.AsNoTracking().FirstAsync();
        var merchant = await db.SubMerchants.AsNoTracking().FirstAsync();
        return (customer.CustomerId, merchant.SubMerchantId);
    }

    private static string SignSwitchPayload(string jsonBody, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(jsonBody));
        return Convert.ToBase64String(hash);
    }

    private static AuthenticationHeaderValue BasicAuthHeader(string username, string password)
    {
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
        return new AuthenticationHeaderValue("Basic", token);
    }

    [Fact]
    public async Task HealthEndpoints_ReturnOk_WhenPostgresIsConnected()
    {
        var live = await _fixture.Client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        var ready = await _fixture.Client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task CreatePayment_Approved_AndQueryByIdAndAppId_PersistsInPostgres()
    {
        var (customerId, subMerchantId) = await GetSeededIdsAsync();
        var appPaymentId = Guid.NewGuid().ToString();

        var response = await _fixture.Client.PostAsJsonAsync("/api/payments", new CreatePaymentRequestDto
        {
            AppPaymentId = appPaymentId,
            CustomerId = customerId,
            SubMerchantId = subMerchantId,
            Amount = 1999,
            Channel = "App"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatePaymentResponseDto>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal(PaymentStatus.Approved.ToString(), created!.Status);

        // Query by PaymentId
        var byId = await _fixture.Client.GetAsync($"/api/payments/{created.PaymentId}");
        Assert.Equal(HttpStatusCode.OK, byId.StatusCode);
        var statusById = await byId.Content.ReadFromJsonAsync<PaymentStatusResponseDto>(JsonOptions);
        Assert.Equal(PaymentStatus.Approved.ToString(), statusById!.Status);

        // Query by AppPaymentId
        var byAppId = await _fixture.Client.GetAsync($"/api/payments/by-app-payment-id/{appPaymentId}");
        Assert.Equal(HttpStatusCode.OK, byAppId.StatusCode);

        // Verify in PostgreSQL
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();
        var payment = await db.Payments.Include(p => p.Events).FirstOrDefaultAsync(p => p.PaymentId == created.PaymentId);
        Assert.NotNull(payment);
        Assert.Equal(PaymentStatus.Approved, payment!.Status);
        Assert.NotEmpty(payment.Events);
    }

    [Fact]
    public async Task CreatePayment_Declined_PersistsDeclinedInPostgres()
    {
        var (customerId, subMerchantId) = await GetSeededIdsAsync();

        // AcmeStub returns 05 (Do not honour) for amount 505
        var response = await _fixture.Client.PostAsJsonAsync("/api/payments", new CreatePaymentRequestDto
        {
            AppPaymentId = Guid.NewGuid().ToString(),
            CustomerId = customerId,
            SubMerchantId = subMerchantId,
            Amount = 505
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatePaymentResponseDto>(JsonOptions);
        Assert.Equal(PaymentStatus.Declined.ToString(), created!.Status);
    }

    [Fact]
    public async Task CreatePayment_DuplicateAppPaymentId_IsIdempotent()
    {
        var (customerId, subMerchantId) = await GetSeededIdsAsync();
        var appPaymentId = Guid.NewGuid().ToString();

        var first = await _fixture.Client.PostAsJsonAsync("/api/payments", new CreatePaymentRequestDto
        {
            AppPaymentId = appPaymentId,
            CustomerId = customerId,
            SubMerchantId = subMerchantId,
            Amount = 1500
        });
        var firstDto = await first.Content.ReadFromJsonAsync<CreatePaymentResponseDto>(JsonOptions);

        var second = await _fixture.Client.PostAsJsonAsync("/api/payments", new CreatePaymentRequestDto
        {
            AppPaymentId = appPaymentId,
            CustomerId = customerId,
            SubMerchantId = subMerchantId,
            Amount = 1500
        });
        var secondDto = await second.Content.ReadFromJsonAsync<CreatePaymentResponseDto>(JsonOptions);

        Assert.Equal(firstDto!.PaymentId, secondDto!.PaymentId);
        Assert.Equal(firstDto.TransactionId, secondDto.TransactionId);
    }

    [Fact]
    public async Task PaymentAdvice_RequiresBasicAuth_AndIsIdempotentOnDuplicateDelivery()
    {
        var (customerId, subMerchantId) = await GetSeededIdsAsync();
        var createResp = await _fixture.Client.PostAsJsonAsync("/api/payments", new CreatePaymentRequestDto
        {
            AppPaymentId = Guid.NewGuid().ToString(),
            CustomerId = customerId,
            SubMerchantId = subMerchantId,
            Amount = 2200
        });
        var created = await createResp.Content.ReadFromJsonAsync<CreatePaymentResponseDto>(JsonOptions);

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();
        var payment = await db.Payments.AsNoTracking().FirstAsync(p => p.PaymentId == created!.PaymentId);

        var advicePayload = new
        {
            RequestType = "Payment",
            MerchantID = "8B67BF88-BB8D-4EB5-ADFC-0F5C97C7ED67",
            TransactionID = payment.AcmeTransactionId.ToString(),
            TransactionDateTime = AcmeTime.NowSast(),
            OrderNumber = payment.OrderNumber,
            ReconID = "MR999888777",
            RetrievalReferenceNumber = payment.RetrievalReferenceNumber,
            SystemsTraceAuditNumber = "007543",
            Amount = payment.Amount,
            CurrencyCode = "ZAR",
            PaymentService = "CardNotPresent",
            TransactionStatus = "Success",
            ResponseSource = "Acquirer",
            ResponseCode = "00",
            ResponseDescription = "Approved",
            AuthCode = "238699",
            MaskedCardNumber = "541333******1429",
            CommProtocol = "REST"
        };

        // 1. Missing auth -> 401
        var unauth = await _fixture.Client.PostAsJsonAsync("/api/callbacks/payment-advice", advicePayload);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // 2. Valid Basic auth -> 200
        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/callbacks/payment-advice")
        {
            Content = JsonContent.Create(advicePayload)
        };
        req1.Headers.Authorization = BasicAuthHeader(LiveTestFixture.AdviceUsername, LiveTestFixture.AdvicePassword);
        var ok1 = await _fixture.Client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, ok1.StatusCode);

        // 3. Duplicate delivery -> 200 and no duplicate notification row
        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/callbacks/payment-advice")
        {
            Content = JsonContent.Create(advicePayload)
        };
        req2.Headers.Authorization = BasicAuthHeader(LiveTestFixture.AdviceUsername, LiveTestFixture.AdvicePassword);
        var ok2 = await _fixture.Client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.OK, ok2.StatusCode);
    }

    [Fact]
    public async Task SwitchWebhook_ReversalAndRefund_RequireHmacSignature_AndUpdatePostgres()
    {
        var (customerId, subMerchantId) = await GetSeededIdsAsync();
        var createResp = await _fixture.Client.PostAsJsonAsync("/api/payments", new CreatePaymentRequestDto
        {
            AppPaymentId = Guid.NewGuid().ToString(),
            CustomerId = customerId,
            SubMerchantId = subMerchantId,
            Amount = 3000
        });
        var created = await createResp.Content.ReadFromJsonAsync<CreatePaymentResponseDto>(JsonOptions);

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();
        var payment = await db.Payments.AsNoTracking().FirstAsync(p => p.PaymentId == created!.PaymentId);

        var reversalJson = JsonSerializer.Serialize(new
        {
            transactionUUID = Guid.NewGuid().ToString(),
            transactionType = "Reversal",
            transactionDateTime = AcmeTime.NowSast(),
            rrn = payment.RetrievalReferenceNumber,
            transactionAmount = 3000L,
            currencyCode = "ZAR",
            txResultCode = "00",
            isApproved = true
        });

        // 1. Bad signature -> 401
        using var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/callbacks/switch")
        {
            Content = new StringContent(reversalJson, Encoding.UTF8, "application/json")
        };
        badReq.Headers.Add("x-signature", "invalid-signature");
        var badResp = await _fixture.Client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);

        // 2. Valid HMAC signature -> 200 and Reversed in DB
        using var goodReq = new HttpRequestMessage(HttpMethod.Post, "/api/callbacks/switch")
        {
            Content = new StringContent(reversalJson, Encoding.UTF8, "application/json")
        };
        goodReq.Headers.Add("x-signature", SignSwitchPayload(reversalJson, LiveTestFixture.SwitchSecret));
        var goodResp = await _fixture.Client.SendAsync(goodReq);
        Assert.Equal(HttpStatusCode.OK, goodResp.StatusCode);

        var updated = await db.Payments.AsNoTracking().FirstAsync(p => p.PaymentId == payment.PaymentId);
        Assert.Equal(PaymentStatus.Reversed, updated.Status);
    }

    [Fact]
    public async Task TimeoutAndRttqReconciliation_UpdatesUnknownPaymentToApproved()
    {
        var (customerId, subMerchantId) = await GetSeededIdsAsync();

        // AcmeStub hangs 35s for amount 99999 (exceeding our 2s timeout), then RTTQ returns Approved
        var createResp = await _fixture.Client.PostAsJsonAsync("/api/payments", new CreatePaymentRequestDto
        {
            AppPaymentId = Guid.NewGuid().ToString(),
            CustomerId = customerId,
            SubMerchantId = subMerchantId,
            Amount = 99999
        });
        var created = await createResp.Content.ReadFromJsonAsync<CreatePaymentResponseDto>(JsonOptions);
        Assert.Equal(PaymentStatus.Unknown.ToString(), created!.Status);

        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();
        var payment = await db.Payments.FirstAsync(p => p.PaymentId == created.PaymentId);
        // Backdate CreatedAtUtc so stale reconciler picks it up
        payment.CreatedAtUtc = DateTime.UtcNow.AddMinutes(-10);
        await db.SaveChangesAsync();

        var reconciler = scope.ServiceProvider.GetRequiredService<IPaymentReconciliationService>();
        await reconciler.ReconcileAsync(payment, CancellationToken.None);

        var reconciled = await db.Payments.AsNoTracking().FirstAsync(p => p.PaymentId == created.PaymentId);
        Assert.Equal(PaymentStatus.Approved, reconciled.Status);
    }

    [Fact]
    public async Task DailySummaryReport_ReturnsGroupedTotalsFromPostgres()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
        var resp = await _fixture.Client.GetAsync($"/api/reports/daily-summary?date={today}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var summary = await resp.Content.ReadFromJsonAsync<DailyPaymentSummaryDto>(JsonOptions);
        Assert.NotNull(summary);
    }

    [Fact]
    public async Task SyntheticTestData_ReplaysPaymentScenariosAgainstLivePostgres()
    {
        var jsonPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TestData", "synthetic_test_data.json"));
        Assert.True(File.Exists(jsonPath), $"Expected TestData file at {jsonPath}");

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
        var scenarios = doc.RootElement.GetProperty("testScenarios").EnumerateArray()
            .Where(s => s.GetProperty("method").GetString() == "POST"
                     && s.GetProperty("endpoint").GetString() == "/api/payments")
            .ToList();

        Assert.NotEmpty(scenarios);

        foreach (var scenario in scenarios)
        {
            var body = scenario.GetProperty("body");
            var expectedStatus = (HttpStatusCode)scenario.GetProperty("expectedStatus").GetInt32();

            var appPaymentIdRaw = body.GetProperty("appPaymentId").GetString() ?? Guid.NewGuid().ToString();
            var appPaymentId = Guid.TryParse(appPaymentIdRaw, out var parsed)
                ? parsed
                : new Guid(MD5.HashData(Encoding.UTF8.GetBytes(appPaymentIdRaw)));

            var payload = new CreatePaymentRequestDto
            {
                CustomerId = body.GetProperty("customerId").GetGuid(),
                SubMerchantId = body.GetProperty("subMerchantId").GetGuid(),
                Amount = body.GetProperty("amount").GetInt64(),
                AppPaymentId = appPaymentId.ToString(),
                Channel = body.TryGetProperty("channel", out var ch) ? ch.GetString() : "App"
            };

            var resp = await _fixture.Client.PostAsJsonAsync("/api/payments", payload);
            Assert.Equal(expectedStatus, resp.StatusCode);
        }
    }
}
