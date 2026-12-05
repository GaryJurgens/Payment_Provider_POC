using AcmeStub.Services;

namespace AcmeStub.Endpoints;

public static class StubControlEndpoints
{
    public static void MapStubControlEndpoints(this WebApplication app)
    {
        app.MapPost("/stub/reversal/{rrn}", async (string rrn, StubTransactionStore store, StubCallbackSender callbacks) =>
            store.TryGetByRrn(rrn, out var tx)
                ? Results.Ok(new { webhookStatus = await callbacks.SendWebhookAsync(tx!, "Reversal", tx!.Amount) })
                : Results.NotFound());

        app.MapPost("/stub/refund/{rrn}", async (string rrn, long? amount, StubTransactionStore store, StubCallbackSender callbacks) =>
            store.TryGetByRrn(rrn, out var tx)
                ? Results.Ok(new { webhookStatus = await callbacks.SendWebhookAsync(tx!, "Refund", amount ?? tx!.Amount) })
                : Results.NotFound());

        app.MapPost("/stub/advice/{rrn}", (string rrn, int? times, StubTransactionStore store, StubCallbackSender callbacks) =>
        {
            if (!store.TryGetByRrn(rrn, out var tx)) return Results.NotFound();
            _ = callbacks.SendAdviceAsync(tx!, 0, times ?? 1);
            return Results.Accepted();
        });

        app.MapGet("/health", () => Results.Ok());
    }
}
