using System.Text.Json.Nodes;
using AcmeStub.Models;
using AcmeStub.Services;

namespace AcmeStub.Endpoints;

public static class AcmeGatewayEndpoints
{
    public static void MapAcmeGatewayEndpoints(this WebApplication app)
    {
        app.MapPost("/api/payment", async (
            HttpRequest http,
            StubOptions opts,
            StubTransactionStore store,
            StubCallbackSender callbacks,
            ILoggerFactory loggerFactory) =>
        {
            var logger = loggerFactory.CreateLogger("AcmeStub.Gateway");

            if (http.Headers.Authorization.ToString() != $"Bearer {opts.ApiKey}")
                return Results.Json(new { ResponseDetail = new { Code = "E02" } }, statusCode: 401);

            JsonNode? root;
            try { root = await JsonNode.ParseAsync(http.Body); }
            catch { return Results.Json(new { ResponseDetail = new { Code = "E01" } }, statusCode: 400); }

            var pr = root?["PaymentRequest"];
            var transactionId = pr?["TransactionID"]?.GetValue<string>();
            var orderNumber = pr?["OrderNumber"]?.GetValue<string>();
            var amount = pr?["Amount"]?.GetValue<long>();
            if (pr is null || transactionId is null || orderNumber is null || amount is null)
                return Results.Json(new { ResponseDetail = new { Code = "E01" } }, statusCode: 400);

            if (store.TryGetByTransactionId(transactionId, out var existing))
            {
                logger.LogInformation("Replaying outcome for {TransactionId}", transactionId);
                return Results.Json(StubResponseFactory.OutcomeEnvelope(existing!), statusCode: 200);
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
                DateTime = StubResponseFactory.NowSast(),
                ReconId = "MR" + Random.Shared.NextInt64(100000000, 999999999),
                AuthCode = Random.Shared.Next(100000, 999999).ToString(),
                Code = amount == 5100 ? "51" : amount == 505 ? "05" : "00"
            };

            if (!store.TryAddByRrn(rrn, tx))
            {
                store.TryGetByRrn(rrn, out var holder);
                var conflict = StubResponseFactory.Envelope(
                    holder!,
                    "Failure",
                    "Application",
                    "E09",
                    "Retrieval Reference Number already in use",
                    "We could not process that payment.",
                    false);
                return Results.Json(conflict, statusCode: 409);
            }

            store.SetByTransactionId(transactionId, tx);
            logger.LogInformation("Payment {TransactionId} rrn={Rrn} amount={Amount} -> {Code}", transactionId, rrn, amount, tx.Code);

            switch (amount)
            {
                case 99999:
                    _ = callbacks.SendAdviceAsync(tx, 40_000, 1);
                    await Task.Delay(TimeSpan.FromSeconds(35));
                    return Results.Json(StubResponseFactory.OutcomeEnvelope(tx));
                case 77777:
                    tx.Resolved = false;
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(5000);
                        tx.Resolved = true;
                        await callbacks.SendAdviceAsync(tx, 0, 1);
                    });
                    return Results.Json(StubResponseFactory.Envelope(
                        tx, "Processing", "Application", "PEND",
                        "EFT collection pending", "We are waiting for your bank.", false));
                case 22222:
                    _ = callbacks.SendAdviceAsync(tx, 1000, 2);
                    break;
                case 33333:
                    _ = callbacks.SendAdviceAsync(tx, 8000, 1);
                    break;
                default:
                    _ = callbacks.SendAdviceAsync(tx, 1000, 1);
                    break;
            }

            return Results.Json(StubResponseFactory.OutcomeEnvelope(tx));
        });

        app.MapGet("/apirttq/query/Merchant/{merchantId}", (
            HttpRequest http,
            string merchantId,
            string? TransactionID,
            string? OrderNumber,
            StubOptions opts,
            StubTransactionStore store) =>
        {
            if (http.Headers.Authorization.ToString() != $"Bearer {opts.ApiKey}")
                return Results.Json(new { ResponseDetail = new { Code = "E02" } }, statusCode: 401);

            Tx? tx = null;
            if (TransactionID is not null) store.TryGetByTransactionId(TransactionID, out tx);
            else if (OrderNumber is not null)
                store.TryGetByRrn(OrderNumber.Length >= 12 ? OrderNumber[..12] : OrderNumber, out tx);

            if (tx is null) return Results.NotFound();

            return tx.Resolved
                ? Results.Json(StubResponseFactory.OutcomeEnvelope(tx))
                : Results.Json(StubResponseFactory.Envelope(
                    tx, "Processing", "Application", "PEND",
                    "EFT collection pending", "We are waiting for your bank.", false));
        });
    }
}
