using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Hosting;
using Zapper_Technical_Test.Payments.Infrastructure.Logging;
using Zapper_Technical_Test.Payments.Infrastructure.Persistence;
using Zapper_Technical_Test.Payments.Infrastructure.Repositories;

namespace Zapper_Technical_Test.Payments.Infrastructure.DependencyInjection
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            services.Configure<AcmePayOptions>(
                configuration.GetSection(AcmePayOptions.SectionName));
            services.Configure<AcmeCallbackOptions>(
                configuration.GetSection(AcmeCallbackOptions.SectionName));
            services.Configure<ReconciliationOptions>(
                configuration.GetSection(ReconciliationOptions.SectionName));
            services.Configure<ShutdownOptions>(
                configuration.GetSection(ShutdownOptions.SectionName));
            services.Configure<DatabaseLoggingOptions>(
                configuration.GetSection(DatabaseLoggingOptions.SectionName));

            services.AddSingleton<DatabaseLogSink>();
            services.AddSingleton<ILoggerProvider, DatabaseLoggerProvider>();
            services.AddHostedService<DatabaseLogFlushHostedService>();

            services.AddSingleton<InFlightRequestTracker>();
            services.AddSingleton<AcmeRateLimiter>();
            services.AddTransient<AcmeRateLimitingHandler>();

            services.AddDbContext<ZapperDBContext>((serviceProvider, options) =>
            {
                var config = serviceProvider.GetRequiredService<IConfiguration>();
                options.UseNpgsql(config.GetConnectionString("Default"));
            });

            services.AddScoped<IPaymentRepository, PaymentRepository>();
            services.AddScoped<ICustomerRepository, CustomerRepository>();
            services.AddScoped<ISubMerchantRepository, SubMerchantRepository>();
            services.AddScoped<IPaymentNotificationRepository, PaymentNotificationRepository>();
            services.AddSingleton<IAcmeRequestLogWriter, EfAcmeRequestLogWriter>();
            services.AddScoped<IUnitOfWork, EfUnitOfWork>();

            services.AddScoped<IPaymentService, PaymentService>();
            services.AddScoped<IPaymentStatusService, PaymentStatusService>();
            services.AddScoped<IPaymentNotificationService, PaymentNotificationService>();
            services.AddScoped<IDailyPaymentSummaryService, DailyPaymentSummaryService>();
            services.AddScoped<IPaymentReconciliationService, PaymentReconciliationService>();
            services.AddHostedService<GracefulShutdownHostedService>();
            services.AddHostedService<StalePaymentReconciler>();

            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<AcmeCircuitBreaker>();

            // IAcmePayService = circuit breaker decorating the typed HttpClient service.
            services.AddScoped<IAcmePayService>(sp =>
                new CircuitBreakingAcmePayService(
                    sp.GetRequiredService<AcmePayService>(),
                    sp.GetRequiredService<AcmeCircuitBreaker>(),
                    sp.GetRequiredService<IAcmeRequestLogWriter>()));

            services.AddHttpClient<AcmePayService>(
                (serviceProvider, client) =>
                {
                    var options = serviceProvider
                        .GetRequiredService<IOptionsMonitor<AcmePayOptions>>()
                        .CurrentValue;

                    if (string.IsNullOrWhiteSpace(options.BaseUrl))
                    {
                        throw new InvalidOperationException("Acme BaseUrl is not configured.");
                    }

                    client.BaseAddress = new Uri(options.BaseUrl);

                    client.DefaultRequestHeaders.Accept.Add(
                        new MediaTypeWithQualityHeaderValue("application/json"));

                    // Acme API authentication: bearer token.
                    if (!string.IsNullOrWhiteSpace(options.ApiKey))
                    {
                        client.DefaultRequestHeaders.Authorization =
                            new AuthenticationHeaderValue("Bearer", options.ApiKey);
                    }

                    // Timeout is enforced by AcmePayService so it can be told apart
                    // from caller cancellation.
                    client.Timeout = Timeout.InfiniteTimeSpan;
                })
                .AddHttpMessageHandler<AcmeRateLimitingHandler>()
                // Pooled, bounded connections: Acme allows 20 req/s and closes idle
                // connections after 60s, so recycle ours sooner and cap concurrency.
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    PooledConnectionIdleTimeout = TimeSpan.FromSeconds(45),
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                    MaxConnectionsPerServer = 50,
                    ConnectTimeout = TimeSpan.FromSeconds(5)
                });

            return services;
        }
    }
}
