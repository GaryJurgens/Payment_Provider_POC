using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using System.Text.Json.Nodes;
using Zapper_Technical_Test.Payments.Application.DTOS.Acme;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Payments.Tests;

/// <summary>Scriptable stand-in for the Acme gateway (the database is real, Acme is not).</summary>
public sealed class FakeAcme : IAcmePayService
{
    public Func<AcmePaymentRequestDto, AcmePaymentResponseDto> OnSubmit { get; set; } = req => Respond(req, "00");
    public Func<string, AcmeRttqResponseDto?> OnQuery { get; set; } = _ => null;
    public int SubmitCalls;

    public Task<AcmePaymentResponseDto> SubmitPaymentAsync(AcmePaymentRequestDto request, CancellationToken ct)
    {
        Interlocked.Increment(ref SubmitCalls);
        return Task.FromResult(OnSubmit(request));
    }

    public Task<AcmeRttqResponseDto?> QueryTransactionAsync(string transactionId, CancellationToken ct) =>
        Task.FromResult(OnQuery(transactionId));

    public static AcmePaymentResponseDto Respond(AcmePaymentRequestDto req, string code, string status = "Success") =>
        new()
        {
            PaymentResponse = Body(req.PaymentRequest.TransactionID, req.PaymentRequest.OrderNumber,
                req.PaymentRequest.Amount, code, status)
        };

    public static AcmePaymentResponseBodyDto Body(string transactionId, string order, long amount, string code, string status = "Success") =>
        new()
        {
            TransactionID = transactionId,
            OrderNumber = order,
            ReconID = "MR1",
            AuthCode = code == "00" ? "123456" : "",
            AuthAmount = code == "00" ? amount : null,
            TransactionStatus = status,
            ResponseDetail = new AcmeResponseDetailDto { Source = "Acquirer", Code = code, Description = "test" }
        };
}

/// <summary>
/// Real PostgreSQL. Connection string: env ZAPPER_TEST_DB, else ConnectionStrings:Default from the
/// repo's appsettings.json. Every run creates its OWN schema (search_path) and drops it afterwards,
/// so existing data in the database is never read or modified.
/// Set REQUIRE_DB_TESTS=1 to fail (instead of silently skipping) when the database is unreachable.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private string? _baseConnection;
    private string? _schema;
    private ServiceProvider? _provider;

    public bool Available => _provider is not null;
    public string? UnavailableReason { get; private set; }

    public async Task InitializeAsync()
    {
        _baseConnection = ResolveConnectionString();
        if (_baseConnection is null)
        {
            UnavailableReason = "No connection string (set ZAPPER_TEST_DB or ConnectionStrings:Default).";
            Require();
            return;
        }

        try
        {
            _schema = "it_" + Guid.NewGuid().ToString("N")[..12];

            await using (var admin = new NpgsqlConnection(_baseConnection))
            {
                await admin.OpenAsync();
                await using var cmd = new NpgsqlCommand($"CREATE SCHEMA \"{_schema}\"", admin);
                await cmd.ExecuteNonQueryAsync();
            }

            var scoped = new NpgsqlConnectionStringBuilder(_baseConnection) { SearchPath = _schema, Pooling = true };

            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
            services.AddDbContext<ZapperDBContext>(o => o.UseNpgsql(scoped.ConnectionString));
            services.AddSingleton(Options.Create(new AcmePayOptions { MerchantId = "8B67BF88-BB8D-4EB5-ADFC-0F5C97C7ED67" }));
            services.AddSingleton(Options.Create(new ReconciliationOptions { StaleAfterSeconds = 1, NotFoundGraceMinutes = 10 }));
            services.AddScoped<FakeAcme>();
            services.AddScoped<IAcmePayService>(sp => sp.GetRequiredService<FakeAcme>());
            services.AddScoped<IPaymentRepository, PaymentRepository>();
            services.AddScoped<ICustomerRepository, CustomerRepository>();
            services.AddScoped<ISubMerchantRepository, SubMerchantRepository>();
            services.AddScoped<IPaymentNotificationRepository, PaymentNotificationRepository>();
            services.AddScoped<IUnitOfWork, EfUnitOfWork>();
            services.AddScoped<IPaymentService, PaymentService>();
            services.AddScoped<IPaymentStatusService, PaymentStatusService>();
            services.AddScoped<IPaymentNotificationService, PaymentNotificationService>();
            services.AddScoped<IDailyPaymentSummaryService, DailyPaymentSummaryService>();
            services.AddScoped<IPaymentReconciliationService, PaymentReconciliationService>();
            _provider = services.BuildServiceProvider();

            await using var scope = _provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();
            var script = db.Database.GenerateCreateScript();
            var conn = (NpgsqlConnection)db.Database.GetDbConnection();
            await conn.OpenAsync();
            await using var create = new NpgsqlCommand(script, conn);
            await create.ExecuteNonQueryAsync();
        }
        catch (Exception ex)
        {
            UnavailableReason = "Database unavailable: " + ex.Message;
            _provider?.Dispose();
            _provider = null;
            Require();
        }
    }

    public async Task DisposeAsync()
    {
        _provider?.Dispose();
        if (_baseConnection is not null && _schema is not null && Available)
        {
            try
            {
                NpgsqlConnection.ClearAllPools();
                await using var admin = new NpgsqlConnection(_baseConnection);
                await admin.OpenAsync();
                await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{_schema}\" CASCADE", admin);
                await cmd.ExecuteNonQueryAsync();
            }
            catch
            {
                // best effort cleanup of the throw-away schema
            }
        }
    }

    public AsyncServiceScope NewScope(Action<FakeAcme>? configure = null)
    {
        var scope = _provider!.CreateAsyncScope();
        configure?.Invoke(scope.ServiceProvider.GetRequiredService<FakeAcme>());
        return scope;
    }

    /// <summary>Creates a customer with one stored card, and a sub-merchant.</summary>
    public async Task<(Guid CustomerId, Guid MerchantId)> SeedAsync()
    {
        await using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();

        var customerId = Medo.Uuid7.NewGuid();
        var merchantId = Medo.Uuid7.NewGuid();

        db.Customers.Add(new Customer { CustomerId = customerId, Email = "it@example.com", CreatedAtUtc = DateTime.UtcNow });
        db.StoredCards.Add(new StoredCard { StoredCardId = Medo.Uuid7.NewGuid(), CustomerId = customerId, AcmeToken = "tok_" + customerId.ToString("N")[..8] });
        db.SubMerchants.Add(new SubMerchant
        {
            SubMerchantId = merchantId,
            ZapperMerchantId = "ZAP" + Random.Shared.Next(1000000, 9999999),
            TradingName = "IT Merchant " + merchantId.ToString("N")[..6],
            City = "Cape Town",
            Region = "WC",
            Country = "ZA",
            MerchantCategoryCode = "5812"
        });
        await db.SaveChangesAsync();
        return (customerId, merchantId);
    }

    public async Task<T> QueryAsync<T>(Func<ZapperDBContext, Task<T>> query)
    {
        await using var scope = NewScope();
        return await query(scope.ServiceProvider.GetRequiredService<ZapperDBContext>());
    }

    private static void Require()
    {
        if (Environment.GetEnvironmentVariable("REQUIRE_DB_TESTS") == "1")
        {
            throw new InvalidOperationException("REQUIRE_DB_TESTS=1 but the test database is not available.");
        }
    }

    private static string? ResolveConnectionString()
    {
        var env = Environment.GetEnvironmentVariable("ZAPPER_TEST_DB");
        if (!string.IsNullOrWhiteSpace(env)) return env;

        // Walk up from the test binaries to the repo's appsettings.json.
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "appsettings.json");
            if (!File.Exists(file)) continue;

            var cs = JsonNode.Parse(File.ReadAllText(file))?["ConnectionStrings"]?["Default"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(cs)) return cs;
        }

        return null;
    }
}
