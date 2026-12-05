namespace AcmeStub.Services;

public sealed class StubOptions
{
    public string ApiKey { get; init; } = "sk_test_local";
    public string AdviceUrl { get; init; } = "http://localhost:5050/api/callbacks/payment-advice";
    public string WebhookUrl { get; init; } = "http://localhost:5050/api/callbacks/switch";
    public string AdviceUsername { get; init; } = "acme";
    public string AdvicePassword { get; init; } = "acme-pass";
    public string WebhookSecret { get; init; } = "k7Qf2mZr9XpL4vNcA8sTgH3wYbE6dJ5u";

    public static StubOptions FromConfiguration(IConfiguration cfg) => new()
    {
        ApiKey = cfg["ACME_API_KEY"] ?? "sk_test_local",
        AdviceUrl = cfg["ACME_ADVICE_URL"] ?? "http://localhost:5050/api/callbacks/payment-advice",
        WebhookUrl = cfg["ACME_WEBHOOK_URL"] ?? "http://localhost:5050/api/callbacks/switch",
        AdviceUsername = cfg["ACME_ADVICE_USERNAME"] ?? "acme",
        AdvicePassword = cfg["ACME_ADVICE_PASSWORD"] ?? "acme-pass",
        WebhookSecret = cfg["ACME_WEBHOOK_SECRET"] ?? "k7Qf2mZr9XpL4vNcA8sTgH3wYbE6dJ5u"
    };
}
