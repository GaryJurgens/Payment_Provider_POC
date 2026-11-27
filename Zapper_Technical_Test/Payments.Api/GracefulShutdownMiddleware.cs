using Microsoft.Extensions.Options;
using System.Globalization;
using Zapper_Technical_Test.Payments.Infrastructure.Hosting;

namespace Zapper_Technical_Test.Payments.Api
{
    public static class GracefulShutdownExtensions
    {
        public static IApplicationBuilder UseGracefulShutdown(this IApplicationBuilder app) =>
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/health"))
                {
                    await next();
                    return;
                }

                var tracker = context.RequestServices.GetRequiredService<InFlightRequestTracker>();
                var options = context.RequestServices.GetRequiredService<IOptionsMonitor<ShutdownOptions>>().CurrentValue;

                if (!tracker.TryBeginRequest(
                        context.Request.Method,
                        context.Request.Path.Value ?? "/",
                        out var requestId,
                        options.RejectNewRequestsDuringShutdown))
                {
                    var logger = context.RequestServices
                        .GetRequiredService<ILoggerFactory>()
                        .CreateLogger("GracefulShutdown");
                    logger.LogWarning(
                        "Rejecting {Method} {Path} with 503 because shutdown is in progress",
                        context.Request.Method, context.Request.Path);

                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    context.Response.Headers.RetryAfter =
                        Math.Max(1, options.RetryAfterSeconds).ToString(CultureInfo.InvariantCulture);
                    context.Response.Headers.Connection = "close";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        error = "Service is shutting down. Please retry."
                    });
                    return;
                }

                context.Response.OnStarting(() =>
                {
                    if (tracker.IsShuttingDown && !context.Response.Headers.ContainsKey("Connection"))
                    {
                        context.Response.Headers.Connection = "close";
                    }

                    return Task.CompletedTask;
                });

                try
                {
                    await next();
                }
                finally
                {
                    tracker.EndRequest(requestId);
                }
            });
    }
}
