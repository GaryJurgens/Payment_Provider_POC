using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AcmeStub.Models;

namespace AcmeStub.Services;

public sealed class StubCallbackSender
{
    private static readonly JsonSerializerOptions Camel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IHttpClientFactory _factory;
    private readonly StubOptions _options;
    private readonly ILogger<StubCallbackSender> _logger;

    public StubCallbackSender(IHttpClientFactory factory, StubOptions options, ILogger<StubCallbackSender> logger)
    {
        _factory = factory;
        _options = options;
        _logger = logger;
    }

    public async Task SendAdviceAsync(Tx tx, int delayMs, int times)
    {
        if (delayMs > 0) await Task.Delay(delayMs);

        var payload = new JsonObject
        {
            ["RequestType"] = "Payment",
            ["MerchantID"] = tx.MerchantId,
            ["TransactionID"] = tx.TransactionId,
            ["TransactionDateTime"] = tx.DateTime,
            ["OrderNumber"] = tx.OrderNumber,
            ["ReconID"] = tx.ReconId,
            ["RetrievalReferenceNumber"] = tx.Rrn,
            ["SystemsTraceAuditNumber"] = Random.Shared.Next(1000, 9999).ToString(),
            ["Amount"] = tx.Amount,
            ["CurrencyCode"] = tx.Currency,
            ["PaymentService"] = "CardNotPresent",
            ["TransactionStatus"] = "Success",
            ["ResponseSource"] = "Acquirer",
            ["ResponseCode"] = tx.Code,
            ["ResponseDescription"] = tx.Code == "00" ? "Approved" : "Declined",
            ["AuthCode"] = tx.Code == "00" ? tx.AuthCode : "",
            ["MaskedCardNumber"] = "541333******1429",
            ["CommProtocol"] = "REST"
        }.ToJsonString();

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.AdviceUsername}:{_options.AdvicePassword}")));

        for (var i = 0; i < times; i++)
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using var resp = await client.PostAsync(_options.AdviceUrl, content);
                    _logger.LogInformation("Advice {Rrn} -> HTTP {Status}", tx.Rrn, (int)resp.StatusCode);
                    if (resp.IsSuccessStatusCode) break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("Advice {Rrn} failed: {Message}", tx.Rrn, ex.Message);
                }
                await Task.Delay(2000);
            }
        }
    }

    public async Task<int> SendWebhookAsync(Tx tx, string type, long amount)
    {
        var body = JsonSerializer.Serialize(new
        {
            transactionUUID = Guid.NewGuid().ToString(),
            transactionType = type,
            transactionDateTime = StubResponseFactory.NowSast(),
            rrn = tx.Rrn,
            transactionAmount = amount,
            currencyCode = tx.Currency,
            txResultCode = "00",
            isApproved = true
        }, Camel);

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_options.WebhookSecret));
        var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));

        using var req = new HttpRequestMessage(HttpMethod.Post, _options.WebhookUrl)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-signature", signature);

        using var resp = await _factory.CreateClient().SendAsync(req);
        return (int)resp.StatusCode;
    }
}
