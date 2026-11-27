using FastEndpoints;
using Zapper_Technical_Test.Payments.Infrastructure.DependencyInjection;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Configuration comes from the environment (double underscore = section separator),
// e.g. Acme__ApiKey, AcmeCallbacks__SwitchSecret, ConnectionStrings__Default.
// On AWS these are injected from Secrets Manager / SSM by the ECS task definition.
builder.Configuration.AddEnvironmentVariables();

// Give in-flight requests time to finish when ECS sends SIGTERM.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(35));

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddFastEndpoints();

var app = builder.Build();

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

app.UseFastEndpoints();

// Liveness/readiness probe for the ALB / ECS health check.
app.MapGet("/health", async (ZapperDBContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "healthy" })
        : Results.StatusCode(503));

if (app.Configuration.GetValue("Database:InitialiseOnStartup", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();

    // The database container may still be starting.
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await SeedData.InitialiseAsync(db);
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

public partial class Program;
