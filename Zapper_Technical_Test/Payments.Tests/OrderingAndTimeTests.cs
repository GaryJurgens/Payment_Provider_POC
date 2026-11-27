using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Domain;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Payments.Tests;

public class OrderingAndTimeTests
{
    [Theory]
    [InlineData(PaymentStatus.Approved)]
    [InlineData(PaymentStatus.Reversed)]
    [InlineData(PaymentStatus.Refunded)]
    [InlineData(PaymentStatus.PartiallyRefunded)]
    [InlineData(PaymentStatus.Processing)]
    public void Declined_payment_can_never_move_to_any_other_state(PaymentStatus target)
    {
        var p = new Payment { Amount = 1000, Status = PaymentStatus.Declined };
        Assert.False(p.TryTransition(target));
        Assert.Equal(PaymentStatus.Declined, p.Status);
    }

    [Fact]
    public void Declined_then_late_approval_then_refund_all_ignored()
    {
        var p = new Payment { Amount = 1000, Status = PaymentStatus.Pending };
        Assert.True(p.TryTransition(PaymentStatus.Declined));
        Assert.False(p.TryTransition(PaymentStatus.Approved));
        Assert.False(p.TryApplyRefund(100, out _));
        Assert.False(p.TryApplyReversal(out _));
        Assert.Equal(PaymentStatus.Declined, p.Status);
    }

    [Fact]
    public void Approved_cannot_become_declined()
    {
        var p = new Payment { Amount = 1000, Status = PaymentStatus.Approved };
        Assert.False(p.TryTransition(PaymentStatus.Declined));
    }

    [Fact]
    public void Acme_sast_timestamp_is_converted_to_utc()
    {
        var sast = new DateTime(2026, 3, 1, 13, 56, 36, 533, DateTimeKind.Unspecified);
        var utc = AcmeTime.ToUtc(sast);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        Assert.Equal(new DateTime(2026, 3, 1, 11, 56, 36, 533, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void Outgoing_timestamp_is_sast_without_offset_to_the_millisecond()
    {
        var now = AcmeTime.ToSast(new DateTime(2026, 3, 1, 11, 56, 36, 533, DateTimeKind.Utc));
        Assert.Equal(DateTimeKind.Unspecified, now.Kind);
        Assert.Equal("2026-03-01T13:56:36.533", now.ToString("yyyy-MM-ddTHH:mm:ss.fff"));
    }

    // ---- rate limiting / 429 -------------------------------------------

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;
        public int Calls;
        public List<string> Bodies = new();

        public ScriptedHandler(params HttpResponseMessage[] responses) =>
            _responses = new Queue<HttpResponseMessage>(responses);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            return _responses.Dequeue();
        }
    }

    private static HttpResponseMessage TooMany(int retryAfterSeconds = 0)
    {
        var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(retryAfterSeconds));
        return r;
    }

    private static HttpClient Client(ScriptedHandler inner, AcmePayOptions options)
    {
        var opts = Options.Create(options);
        var handler = new AcmeRateLimitingHandler(
            new AcmeRateLimiter(opts), opts, NullLogger<AcmeRateLimitingHandler>.Instance)
        {
            InnerHandler = inner
        };
        return new HttpClient(handler) { BaseAddress = new Uri("http://acme.test") };
    }

    [Fact]
    public async Task Http_429_is_retried_with_the_same_body_then_succeeds()
    {
        var inner = new ScriptedHandler(TooMany(), TooMany(), new HttpResponseMessage(HttpStatusCode.OK));
        var client = Client(inner, new AcmePayOptions { Max429Retries = 3, MaxRetryAfterSeconds = 1 });

        var response = await client.PostAsync("/api/payment", new StringContent("{\"a\":1}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Calls);
        Assert.All(inner.Bodies, b => Assert.Equal("{\"a\":1}", b));
    }

    [Fact]
    public async Task Http_429_gives_up_after_the_retry_budget()
    {
        var inner = new ScriptedHandler(TooMany(), TooMany(), TooMany());
        var client = Client(inner, new AcmePayOptions { Max429Retries = 2, MaxRetryAfterSeconds = 1 });

        var response = await client.PostAsync("/api/payment", new StringContent("{}"));

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(3, inner.Calls);
    }
}
