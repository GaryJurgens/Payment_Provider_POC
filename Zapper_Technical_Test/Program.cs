using FastEndpoints;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Zapper_Technical_Test.Payments.Api;
using Zapper_Technical_Test.Payments.Infrastructure.Configuration;
using Zapper_Technical_Test.Payments.Infrastructure.DependencyInjection;
using Zapper_Technical_Test.Payments.Infrastructure.Hosting;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Load secrets from AWS Secrets Manager when configured (e.g. via AwsSecretsManager__SecretId
// or AwsSecretsManager__RdsSecretId), using the EC2 IAM instance profile via the AWS SDK.
// Environment variables added afterwards still allow explicit local/runtime overrides.
builder.Configuration.AddAwsSecretsManager(builder.Configuration);
builder.Configuration.AddEnvironmentVariables();

// Support running behind an AWS ALB or Nginx/Caddy reverse proxy on EC2.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// Give in-flight requests time to finish when systemd / ECS / Docker sends SIGTERM.
var shutdownTimeoutSeconds = Math.Max(5, builder.Configuration.GetValue("Shutdown:TimeoutSeconds", 35));
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(shutdownTimeoutSeconds));

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddFastEndpoints();

var app = builder.Build();

app.UseForwardedHeaders();

// Callback signatures cover the exact raw body, so allow it to be re-read
// after FastEndpoints has bound the request DTO.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/callbacks"))
    {
        context.Request.EnableBuffering();
    }

    await next();
});

// Last-resort handler: logs the exception with its stack trace and returns a JSON 500
// (without leaking internals) instead of an empty/HTML error page.
app.UseDefaultExceptionHandler();

// One log line per request (method, path, status, duration).
app.UseRequestLogging();

// Track active requests for soft shutdown draining and reject new traffic once draining starts.
app.UseGracefulShutdown();

app.UseFastEndpoints();

// Liveness/readiness probes for ALB / EC2 / ECS health checks.
app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
app.MapGet("/health", async (ZapperDBContext db, InFlightRequestTracker tracker, CancellationToken ct) =>
{
    if (tracker.IsShuttingDown)
    {
        return Results.Json(
            new { status = "draining", activeRequests = tracker.ActiveCount },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    return await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "healthy", activeRequests = tracker.ActiveCount })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
});

if (app.Environment.IsProduction())
{
    WarnIfMissingConfiguration(app.Configuration, app.Logger);
}

var migrateOnStartup = app.Configuration.GetValue("Database:MigrateOnStartup", false);
var initialiseOnStartup = app.Configuration.GetValue("Database:InitialiseOnStartup", true);

if (migrateOnStartup || initialiseOnStartup)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();

    // The database may still be starting or warming up.
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            if (migrateOnStartup)
            {
                await db.Database.MigrateAsync();
            }

            if (initialiseOnStartup)
            {
                await SeedData.InitialiseAsync(db);
            }

            break;
        }
        catch (Exception ex) when (attempt < 10)
        {
            app.Logger.LogWarning(ex, "Database not ready (attempt {Attempt}); retrying", attempt);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

app.Run();

static void WarnIfMissingConfiguration(IConfiguration configuration, ILogger logger)
{
    string[] requiredKeys =
    [
        "ConnectionStrings:Default",
        "Acme:MerchantId",
        "Acme:ApiKey",
        "AcmeCallbacks:AdviceUsername",
        "AcmeCallbacks:AdvicePassword",
        "AcmeCallbacks:SwitchSecret"
    ];

    var missing = requiredKeys
        .Where(key => string.IsNullOrWhiteSpace(configuration[key]))
        .ToArray();

    if (missing.Length > 0)
    {
        logger.LogWarning(
            "Missing production configuration keys: {MissingKeys}. Configure AwsSecretsManager or environment variables.",
            string.Join(", ", missing));
    }
}

public partial class Program;
