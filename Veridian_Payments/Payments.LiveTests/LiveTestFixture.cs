using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Payments.LiveTests;

public sealed class LiveTestFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("veridian_payments_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private Process? _acmeStubProcess;

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public string AcmeStubBaseUrl { get; private set; } = null!;

    public const string ApiKey = "sk_test_live_123";
    public const string AdviceUsername = "acme_advice";
    public const string AdvicePassword = "acme_secret_pw";
    public const string SwitchSecret = "k7Qf2mZr9XpL4vNcA8sTgH3wYbE6dJ5u";

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();

        var stubPort = GetFreePort();
        AcmeStubBaseUrl = $"http://127.0.0.1:{stubPort}";

        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var stubProject = Path.Combine(repoRoot, "AcmeStub", "AcmeStub.csproj");

        var psi = new ProcessStartInfo("dotnet", $"run --project \"{stubProject}\" --urls {AcmeStubBaseUrl}")
        {
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.Environment["ACME_API_KEY"] = ApiKey;
        psi.Environment["ACME_ADVICE_USERNAME"] = AdviceUsername;
        psi.Environment["ACME_ADVICE_PASSWORD"] = AdvicePassword;
        psi.Environment["ACME_WEBHOOK_SECRET"] = SwitchSecret;

        _acmeStubProcess = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start AcmeStub.");

        // Wait for AcmeStub to listen
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        for (var i = 0; i < 40; i++)
        {
            try
            {
                await probe.GetAsync($"{AcmeStubBaseUrl}/apirttq/query/Merchant/00000000-0000-0000-0000-000000000000?TransactionID=probe");
                break;
            }
            catch
            {
                await Task.Delay(250);
            }
        }

        var connectionString = _postgres.GetConnectionString();

        Factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Default"] = connectionString,
                        ["Database:MigrateOnStartup"] = "true",
                        ["Database:InitialiseOnStartup"] = "true",
                        ["Acme:BaseUrl"] = AcmeStubBaseUrl,
                        ["Acme:MerchantId"] = "8B67BF88-BB8D-4EB5-ADFC-0F5C97C7ED67",
                        ["Acme:ApiKey"] = ApiKey,
                        ["Acme:TimeoutSeconds"] = "2",
                        ["AcmeCallbacks:AdviceUsername"] = AdviceUsername,
                        ["AcmeCallbacks:AdvicePassword"] = AdvicePassword,
                        ["AcmeCallbacks:SwitchSecret"] = SwitchSecret
                    });
                });
            });

        Client = Factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        if (_acmeStubProcess is { HasExited: false })
        {
            _acmeStubProcess.Kill(entireProcessTree: true);
            _acmeStubProcess.Dispose();
        }

        await _postgres.DisposeAsync();
    }
}
