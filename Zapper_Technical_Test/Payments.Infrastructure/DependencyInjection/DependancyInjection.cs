using System.Net.Http.Headers;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Services;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;

namespace Zapper_Technical_Test.Payments.Infrastructure.DependencyInjection

{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            services.Configure<AcmePayOptions>(
                configuration.GetSection(
                    AcmePayOptions.SectionName));

            services.AddHttpClient<IAcmePayService, AcmePayService>(
                (serviceProvider, client) =>
                {
                    var options = configuration
                        .GetSection(AcmePayOptions.SectionName)
                        .Get<AcmePayOptions>();

                    if (options is null ||
                        string.IsNullOrWhiteSpace(options.BaseUrl))
                    {
                        throw new InvalidOperationException(
                            "Acme BaseUrl is not configured.");
                    }

                    client.BaseAddress =
                        new Uri(options.BaseUrl);

                    client.DefaultRequestHeaders.Accept.Add(
                        new MediaTypeWithQualityHeaderValue(
                            "application/json"));

                    client.Timeout =
                        Timeout.InfiniteTimeSpan;
                });

            return services;
        }
    }
}
