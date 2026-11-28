namespace AcmeStub.Models;

public sealed class Tx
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
