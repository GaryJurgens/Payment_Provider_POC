using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Fictional Acme Pay gateway (Appendix A). Behaviour is chosen by the payment AMOUNT
// (lowest currency unit) so every scenario can be demonstrated deterministically:
//
//   5100   -> Success + code 51 (declined, insufficient funds)
//   505    -> Success + code 05 (declined, do not honour)
//   99999  -> hangs 35s (client times out); outcome IS approved, advice follows, RTTQ answers
//   77777  -> returns Processing; approved advice follows 5s later
//   22222  -> approved; Payment Advice delivered TWICE (duplicate notification)
//   33333  -> approved; the advice is delayed 8s (arrives after any reversal/refund you trigger)
//   other  -> approved (00)
//
// Same TransactionID is replayed (24h). Same RRN, different TransactionID -> 409 E09.
// Reversals/refunds: POST /stub/reversal/{rrn} and POST /stub/refund/{rrn}?amount=1000

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient();
var app = builder.Build();

var cfg = app.Configuration;
string apiKey = cfg["ACME_API_KEY"] ?? "sk_test_local";
string adviceUrl = cfg["ACME_ADVICE_URL"] ?? "http://localhost:5050/api/callbacks/payment-advice";
string webhookUrl = cfg["ACME_WEBHOOK_URL"] ?? "http://localhost:5050/api/callbacks/switch";
string adviceUser = cfg["ACME_ADVICE_USERNAME"] ?? "acme";
string advicePass = cfg["ACME_ADVICE_PASSWORD"] ?? "acme-pass";
string webhookSecret = cfg["ACME_WEBHOOK_SECRET"] ?? "k7Qf2mZr9XpL4vNcA8sTgH3wYbE6dJ5u";

var pascal = new JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
var camel = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

var byTransaction = new ConcurrentDictionary<string, Tx>();
var byRrn = new ConcurrentDictionary<string, Tx>();
var rnd = new Random();

static string Now() => DateTime.UtcNow.AddHours(2).ToString("yyyy-MM-ddTHH:mm:ss.fff"); // SAST, no offset

bool Authorised(HttpRequest r) =>
    r.Headers.Authorization.ToString() == $"Bearer {apiKey}";

JsonObject Envelope(Tx tx, string status, string source, string code, string description, string clientMessage, bool final)
{
    var body = new JsonObject
    {
        ["TransactionID"] = tx.TransactionId,
        ["TransactionDateTime"] = tx.DateTime,
        ["OrderNumber"] = tx.OrderNumber,
        ["ReconID"] = tx.ReconId,
        ["RetrievalReferenceNumber"] = tx.Rrn,
        ["AuthCode"] = final && code == "00" ? tx.AuthCode : "",
        ["TransactionStatus"] = status,
        ["ResponseDetail"] = new JsonObject
        {
            ["Source"] = source,
            ["Code"] = code,
            ["Description"] = description,
            ["ClientMessage"] = clientMessage
        },
        ["ExtraFieldAcmeAddedLater"] = "ignored" // forward-compatibility check
    };
    if (final && code == "00") body["AuthAmount"] = tx.Amount;

    return new JsonObject
    {
        ["MessageHeader"] = new JsonObject
        {
            ["MessageDateTime"] = Now(),
            ["MessageID"] = Guid.NewGuid().ToString(),
            ["Channel"] = "App"
        },
        ["PaymentResponse"] = body
    };
}

JsonObject OutcomeEnvelope(Tx tx)
{
    return tx.Code == "00"
        ? Envelope(tx, "Success", "Acquirer", "00", "Approved or completed successfully", "Approved.", true)
        : Envelope(tx, "Success", "Acquirer", tx.Code, tx.Code == "51" ? "Insufficient funds" : "Do not honour",
            tx.Code == "51" ? "There was not enough money in the account." : "Your bank declined this payment.", true);
}

async Task SendAdviceAsync(Tx tx, IHttpClientFactory factory, int delayMs, int times)
{
    await Task.Delay(delayMs);
    var payload = new JsonObject
    {
        ["RequestType"] = "Payment",
        ["MerchantID"] = tx.MerchantId,
        ["TransactionID"] = tx.TransactionId,
        ["TransactionDateTime"] = tx.DateTime,
        ["OrderNumber"] = tx.OrderNumber,
        ["ReconID"] = tx.ReconId,
        ["RetrievalReferenceNumber"] = tx.Rrn,
        ["SystemsTraceAuditNumber"] = rnd.Next(1000, 9999).ToString(),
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

    var client = factory.CreateClient();
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
        "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{adviceUser}:{advicePass}")));

    for (var i = 0; i < times; i++)
    {
        // Acme resends up to 3 times when it does not get a 200.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await client.PostAsync(adviceUrl, content);
                app.Logger.LogInformation("Advice {Rrn} -> HTTP {Status}", tx.Rrn, (int)resp.StatusCode);
                if (resp.IsSuccessStatusCode) break;
            }
            catch (Exception ex)
            {
                app.Logger.LogWarning("Advice {Rrn} failed: {Message}", tx.Rrn, ex.Message);
            }
            await Task.Delay(2000);
        }
    }
}

async Task<int> SendWebhookAsync(Tx tx, string type, long amount, IHttpClientFactory factory)
{
    var body = JsonSerializer.Serialize(new
    {
        transactionUUID = Guid.NewGuid().ToString(),
        transactionType = type,
        transactionDateTime = Now(),
        rrn = tx.Rrn,
        transactionAmount = amount,
        currencyCode = tx.Currency,
        txResultCode = "00",
        isApproved = true
    }, camel);

    using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(webhookSecret));
    var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));

    using var req = new HttpRequestMessage(HttpMethod.Post, webhookUrl)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
    req.Headers.Add("x-signature", signature);

    using var resp = await factory.CreateClient().SendAsync(req);
    return (int)resp.StatusCode;
}

app.MapPost("/api/payment", async (HttpRequest http, IHttpClientFactory factory) =>
{
    if (!Authorised(http)) return Results.Json(new { ResponseDetail = new { Code = "E02" } }, statusCode: 401);

    JsonNode? root;
    try { root = await JsonNode.ParseAsync(http.Body); }
    catch { return Results.Json(new { ResponseDetail = new { Code = "E01" } }, statusCode: 400); }

    var pr = root?["PaymentRequest"];
    var transactionId = pr?["TransactionID"]?.GetValue<string>();
    var orderNumber = pr?["OrderNumber"]?.GetValue<string>();
    var amount = pr?["Amount"]?.GetValue<long>();
    if (pr is null || transactionId is null || orderNumber is null || amount is null)
        return Results.Json(new { ResponseDetail = new { Code = "E01" } }, statusCode: 400);

    // Idempotent replay of an already-known TransactionID.
    if (byTransaction.TryGetValue(transactionId, out var existing))
    {
        app.Logger.LogInformation("Replaying outcome for {TransactionId}", transactionId);
        return Results.Json(OutcomeEnvelope(existing), statusCode: 200);
    }

    var rrn = orderNumber.Length >= 12 ? orderNumber[..12] : orderNumber;
    var tx = new Tx
    {
        TransactionId = transactionId,
        MerchantId = pr["MerchantID"]?.GetValue<string>() ?? "",
        OrderNumber = orderNumber,
        Rrn = rrn,
        Amount = amount.Value,
        Currency = pr["CurrencyCode"]?.GetValue<string>() ?? "ZAR",
        DateTime = Now(),
        ReconId = "MR" + rnd.NextInt64(100000000, 999999999),
        AuthCode = rnd.Next(100000, 999999).ToString(),
        Code = amount == 5100 ? "51" : amount == 505 ? "05" : "00"
    };

    if (!byRrn.TryAdd(rrn, tx))
    {
        var holder = byRrn[rrn];
        var conflict = Envelope(holder, "Failure", "Application", "E09",
            "Retrieval Reference Number already in use", "We could not process that payment.", false);
        return Results.Json(conflict, statusCode: 409);
    }
    byTransaction[transactionId] = tx;
    app.Logger.LogInformation("Payment {TransactionId} rrn={Rrn} amount={Amount} -> {Code}", transactionId, rrn, amount, tx.Code);

    switch (amount)
    {
        case 99999: // unresponsive issuer: the outcome is real, the answer is late
            _ = SendAdviceAsync(tx, factory, 40_000, 1);
            await Task.Delay(TimeSpan.FromSeconds(35));
            return Results.Json(OutcomeEnvelope(tx));
        case 77777:
            tx.Resolved = false;
            _ = Task.Run(async () => { await Task.Delay(5000); tx.Resolved = true; await SendAdviceAsync(tx, factory, 0, 1); });
            return Results.Json(Envelope(tx, "Processing", "Application", "PEND", "EFT collection pending", "We are waiting for your bank.", false));
        case 22222:
            _ = SendAdviceAsync(tx, factory, 1000, 2);
            break;
        case 33333:
            _ = SendAdviceAsync(tx, factory, 8000, 1);
            break;
        default:
            _ = SendAdviceAsync(tx, factory, 1000, 1);
            break;
    }

    return Results.Json(OutcomeEnvelope(tx));
});

app.MapGet("/apirttq/query/Merchant/{merchantId}", (HttpRequest http, string merchantId, string? TransactionID, string? OrderNumber) =>
{
    if (!Authorised(http)) return Results.Json(new { ResponseDetail = new { Code = "E02" } }, statusCode: 401);

    Tx? tx = null;
    if (TransactionID is not null) byTransaction.TryGetValue(TransactionID, out tx);
    else if (OrderNumber is not null) byRrn.TryGetValue(OrderNumber.Length >= 12 ? OrderNumber[..12] : OrderNumber, out tx);
    if (tx is null) return Results.NotFound();

    return tx.Resolved
        ? Results.Json(OutcomeEnvelope(tx))
        : Results.Json(Envelope(tx, "Processing", "Application", "PEND", "EFT collection pending", "We are waiting for your bank.", false));
});

// ---- stub control endpoints (not part of Acme's API) ---------------------

app.MapPost("/stub/reversal/{rrn}", async (string rrn, IHttpClientFactory f) =>
    byRrn.TryGetValue(rrn, out var tx)
        ? Results.Ok(new { webhookStatus = await SendWebhookAsync(tx, "Reversal", tx.Amount, f) })
        : Results.NotFound());

app.MapPost("/stub/refund/{rrn}", async (string rrn, long? amount, IHttpClientFactory f) =>
    byRrn.TryGetValue(rrn, out var tx)
        ? Results.Ok(new { webhookStatus = await SendWebhookAsync(tx, "Refund", amount ?? tx.Amount, f) })
        : Results.NotFound());

app.MapPost("/stub/advice/{rrn}", (string rrn, int? times, IHttpClientFactory f) =>
{
    if (!byRrn.TryGetValue(rrn, out var tx)) return Results.NotFound();
    _ = SendAdviceAsync(tx, f, 0, times ?? 1);
    return Results.Accepted();
});

app.MapGet("/health", () => Results.Ok());

app.Run();

sealed class Tx
{
    public string TransactionId { get; init; } = "";
    public string MerchantId { get; init; } = "";
    public string OrderNumber { get; init; } = "";
    public string Rrn { get; init; } = "";
    public long Amount { get; init; }
    public string Currency { get; init; } = "ZAR";
    public string DateTime { get; init; } = "";
    public string ReconId { get; init; } = "";
    public string AuthCode { get; init; } = "";
    public string Code { get; init; } = "00";
    public volatile bool Resolved = true;
}
