using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Net;
using System.Text;
using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Logging;

namespace Payments.Tests;

public class DatabaseLoggingTests
{
    [Fact]
    public async Task Acme_pay_service_records_successful_payment_audit_log()
    {
        var paymentId = Medo.Uuid7.NewGuid();
        var writer = new RecordingAcmeLogWriter();
        var responseJson = """
        {
          "MessageHeader": { "MessageDateTime": "2026-11-27T10:00:00.000", "MessageID": "resp-msg-1", "Channel": "App" },
          "PaymentResponse": {
            "TransactionID": "tx-1",
            "OrderNumber": "123456789012",
            "ReconID": "MR1",
            "AuthCode": "654321",
            "TransactionStatus": "Success",
            "ResponseDetail": { "Source": "Acquirer", "Code": "00", "Description": "Approved" },
            "AuthAmount": 1999
          }
        }
        """;

        var httpClient = new HttpClient(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            }))
        {
            BaseAddress = new Uri("https://acme.test")
        };

        var service = new AcmePayService(
            httpClient,
            new SimpleOptionsMonitor<AcmePayOptions>(new AcmePayOptions { MerchantId = "M1", TimeoutSeconds = 5 }),
            NullLogger<AcmePayService>.Instance,
            writer);

        using var _ = AcmeAuditScope.Begin(paymentId);
        await service.SubmitPaymentAsync(SampleRequest("tx-1", "req-msg-1"), CancellationToken.None);

        var entry = Assert.Single(writer.Entries);
        Assert.Equal(paymentId, entry.PaymentId);
        Assert.Equal("Payment", entry.RequestType);
        Assert.Equal("req-msg-1", entry.RequestMessageId);
        Assert.Equal("resp-msg-1", entry.ResponseMessageId);
        Assert.Equal(200, entry.HttpStatusCode);
        Assert.Contains("tx-1", entry.RequestPayload);
        Assert.Contains("resp-msg-1", entry.ResponsePayload);
        Assert.Null(entry.ErrorMessage);
    }

    [Fact]
    public async Task Acme_pay_service_records_audit_log_on_http_error_and_timeout_and_rttq()
    {
        var paymentId = Medo.Uuid7.NewGuid();
        var writer = new RecordingAcmeLogWriter();

        // 1. 409 Conflict
        var http409 = new HttpClient(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent("""{"MessageHeader":{"MessageID":"err-msg-1"}}""", Encoding.UTF8, "application/json")
            }))
        {
            BaseAddress = new Uri("https://acme.test")
        };

        var svc409 = new AcmePayService(
            http409,
            new SimpleOptionsMonitor<AcmePayOptions>(new AcmePayOptions { MerchantId = "M1", TimeoutSeconds = 5 }),
            NullLogger<AcmePayService>.Instance,
            writer);

        using (AcmeAuditScope.Begin(paymentId))
        {
            await Assert.ThrowsAsync<AcmeApiException>(() =>
                svc409.SubmitPaymentAsync(SampleRequest("tx-2", "req-msg-2"), CancellationToken.None));
        }

        // 2. Timeout
        var httpSlow = new HttpClient(new StubHttpHandler(async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }))
        {
            BaseAddress = new Uri("https://acme.test")
        };

        var svcTimeout = new AcmePayService(
            httpSlow,
            new SimpleOptionsMonitor<AcmePayOptions>(new AcmePayOptions { MerchantId = "M1", TimeoutSeconds = 0 }),
            NullLogger<AcmePayService>.Instance,
            writer);

        using (AcmeAuditScope.Begin(paymentId))
        {
            await Assert.ThrowsAsync<AcmeTimeoutException>(() =>
                svcTimeout.SubmitPaymentAsync(SampleRequest("tx-3", "req-msg-3"), CancellationToken.None));
        }

        // 3. RTTQ 404
        var http404 = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))
        {
            BaseAddress = new Uri("https://acme.test")
        };

        var svcRttq = new AcmePayService(
            http404,
            new SimpleOptionsMonitor<AcmePayOptions>(new AcmePayOptions { MerchantId = "M1" }),
            NullLogger<AcmePayService>.Instance,
            writer);

        using (AcmeAuditScope.Begin(paymentId))
        {
            var rttq = await svcRttq.QueryTransactionAsync("tx-3", CancellationToken.None);
            Assert.Null(rttq);
        }

        Assert.Equal(3, writer.Entries.Count);
        Assert.Equal(409, writer.Entries[0].HttpStatusCode);
        Assert.Equal("err-msg-1", writer.Entries[0].ResponseMessageId);
        Assert.Null(writer.Entries[1].HttpStatusCode);
        Assert.Contains("timed out", writer.Entries[1].ErrorMessage);
        Assert.Equal("Rttq", writer.Entries[2].RequestType);
        Assert.Equal(404, writer.Entries[2].HttpStatusCode);
    }

    [Fact]
    public async Task Circuit_breaker_records_audit_entry_when_open()
    {
        var paymentId = Medo.Uuid7.NewGuid();
        var writer = new RecordingAcmeLogWriter();
        var breaker = new AcmeCircuitBreaker(
            Options.Create(new AcmePayOptions
            {
                CircuitBreakerFailureThreshold = 1,
                CircuitBreakerBreakSeconds = 30
            }),
            TimeProvider.System,
            NullLogger<AcmeCircuitBreaker>.Instance);

        breaker.TryAcquire(out _);
        breaker.RecordFailure();

        var decorator = new CircuitBreakingAcmePayService(new NoopAcme(), breaker, writer);
        using var auditScope = AcmeAuditScope.Begin(paymentId);

        await Assert.ThrowsAsync<AcmeCircuitOpenException>(() =>
            decorator.SubmitPaymentAsync(SampleRequest("tx-open", "req-open"), CancellationToken.None));

        var entry = Assert.Single(writer.Entries);
        Assert.Equal(paymentId, entry.PaymentId);
        Assert.Equal("Payment", entry.RequestType);
        Assert.Contains("circuit breaker is open", entry.ErrorMessage);
    }

    [Fact]
    public void Database_logger_filters_redacts_secrets_extracts_metadata_and_avoids_recursion()
    {
        var options = new DatabaseLoggingOptions { Enabled = true, MinimumLevel = LogLevel.Information };
        var sink = new DatabaseLogSink(Options.Create(options));
        using var provider = new DatabaseLoggerProvider(sink, new SimpleOptionsMonitor<DatabaseLoggingOptions>(options));

        var paymentId = Medo.Uuid7.NewGuid();

        // 1. Verbose EF Core Info should be filtered out; EF Core Warning should be captured.
        var efLogger = provider.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command");
        efLogger.LogInformation("SELECT 1");
        efLogger.LogWarning("Slow query detected");

        // 2. Application logger captures PaymentId and redacts sensitive fields.
        var appLogger = provider.CreateLogger("Zapper_Technical_Test.Payments.Application.Services.PaymentService");
        appLogger.LogInformation("Submitted payment {PaymentId} with ApiKey {ApiKey} and SwitchSecret {SwitchSecret}",
            paymentId, "super_secret_key", "hmac_secret");

        // 3. RequestLog captures Method, Path, TraceId.
        var reqLogger = provider.CreateLogger("RequestLog");
        reqLogger.LogWarning("{Method} {Path} -> {Status} in {ElapsedMs}ms (TraceId {TraceId})",
            "POST", "/api/callbacks/switch", 401, 12L, "trace-abc");

        // 4. Anti-recursion guard suppresses everything inside SuppressCurrentAsyncFlow.
        using (DatabaseLogSink.SuppressCurrentAsyncFlow())
        {
            appLogger.LogError("Should not be enqueued while flushing");
        }

        var items = new List<Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities.ApplicationLog>();
        while (sink.Reader.TryRead(out var item))
        {
            items.Add(item);
        }

        Assert.Equal(3, items.Count);
        Assert.Equal("Slow query detected", items[0].Message);

        Assert.Equal(paymentId, items[1].PaymentId);
        Assert.NotNull(items[1].PropertiesJson);
        Assert.DoesNotContain("super_secret_key", items[1].PropertiesJson);
        Assert.DoesNotContain("hmac_secret", items[1].PropertiesJson);
        Assert.Contains("[REDACTED]", items[1].PropertiesJson);

        Assert.Equal("POST", items[2].RequestMethod);
        Assert.Equal("/api/callbacks/switch", items[2].RequestPath);
        Assert.Equal("trace-abc", items[2].TraceId);
    }

    private static AcmePaymentRequestDto SampleRequest(string txId, string msgId) =>
        new()
        {
            MessageHeader = new AcmeMessageHeaderDto
            {
                MessageDateTime = DateTime.UtcNow,
                MessageID = msgId,
                Channel = "App"
            },
            PaymentRequest = new AcmePaymentRequestBodyDto
            {
                MerchantID = "M1",
                TransactionID = txId,
                OrderNumber = "123456789012",
                Amount = 1999,
                CurrencyCode = "ZAR",
                SubMerchantID = "ZAP001",
                MerchantCategoryCode = "5812",
                CardAcceptorName = "ZAP*CAFE               CAPE TOWN    WCZA"
            }
        };

    private sealed class RecordingAcmeLogWriter : IAcmeRequestLogWriter
    {
        public List<AcmeRequestAuditEntry> Entries { get; } = [];

        public Task WriteAsync(AcmeRequestAuditEntry entry, CancellationToken cancellationToken = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class StubHttpHandler(Func<CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public StubHttpHandler(Func<HttpResponseMessage, HttpResponseMessage> syncHandler)
            : this(_ => Task.FromResult(syncHandler(null!)))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(cancellationToken);
    }

    private sealed class NoopAcme : IAcmePayService
    {
        public Task<AcmePaymentResponseDto> SubmitPaymentAsync(AcmePaymentRequestDto request, CancellationToken ct) =>
            throw new NotImplementedException();

        public Task<AcmeRttqResponseDto?> QueryTransactionAsync(string transactionId, CancellationToken ct) =>
            throw new NotImplementedException();
    }

    private sealed class SimpleOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
