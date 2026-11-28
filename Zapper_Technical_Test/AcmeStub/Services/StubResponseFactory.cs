using System.Text.Json.Nodes;
using AcmeStub.Models;

namespace AcmeStub.Services;

public static class StubResponseFactory
{
    public static string NowSast() =>
        DateTime.UtcNow.AddHours(2).ToString("yyyy-MM-ddTHH:mm:ss.fff");

    public static JsonObject Envelope(
        Tx tx,
        string status,
        string source,
        string code,
        string description,
        string clientMessage,
        bool final)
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

        if (final && code == "00")
        {
            body["AuthAmount"] = tx.Amount;
        }

        return new JsonObject
        {
            ["MessageHeader"] = new JsonObject
            {
                ["MessageDateTime"] = NowSast(),
                ["MessageID"] = Guid.NewGuid().ToString(),
                ["Channel"] = "App"
            },
            ["PaymentResponse"] = body
        };
    }

    public static JsonObject OutcomeEnvelope(Tx tx) =>
        tx.Code == "00"
            ? Envelope(tx, "Success", "Acquirer", "00", "Approved or completed successfully", "Approved.", true)
            : Envelope(
                tx,
                "Success",
                "Acquirer",
                tx.Code,
                tx.Code == "51" ? "Insufficient funds" : "Do not honour",
                tx.Code == "51"
                    ? "There was not enough money in the account."
                    : "Your bank declined this payment.",
                true);
}
