using System.Diagnostics;

public static class RequestLoggingExtensions
{
    /// <summary>Minimal request logging: method, path, status and elapsed time. Bodies are never logged.</summary>
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var logger = context.RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("RequestLog");
            var stopwatch = Stopwatch.StartNew();

            try
            {
                await next();
            }
            finally
            {
                var status = context.Response.StatusCode;
                var level = status >= 500 ? LogLevel.Error : status >= 400 ? LogLevel.Warning : LogLevel.Information;
                var traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
                logger.Log(level, "{Method} {Path} -> {Status} in {ElapsedMs}ms (TraceId {TraceId})",
                    context.Request.Method, context.Request.Path.Value ?? "/", status, stopwatch.ElapsedMilliseconds, traceId);
            }
        });
}
