using FastEndpoints;
using Microsoft.Extensions.Options;
using System.Text;
using Zapper_Technical_Test.Payments.Application.DTOS.Notifications;
using Zapper_Technical_Test.Payments.Application.Exceptions;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Application.Security;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;

namespace Zapper_Technical_Test.Payments.Api.Endpoints.Notifications
{
    /// <summary>
    /// Acme Payment Advice callback (HTTP Basic authentication).
    /// Returns 200 only once the notification is durably processed or a known duplicate,
    /// because Acme retries three times otherwise.
    /// </summary>
    public sealed class PaymentAdviceEndpoint : Endpoint<AcmePaymentAdviceDto>
    {
        private readonly IPaymentNotificationService _notificationService;
        private readonly AcmeCallbackOptions _options;

        public PaymentAdviceEndpoint(
            IPaymentNotificationService notificationService,
            IOptions<AcmeCallbackOptions> options)
        {
            _notificationService = notificationService;
            _options = options.Value;
        }

        public override void Configure()
        {
            Post("/api/callbacks/payment-advice");
            AllowAnonymous(); // callers are authenticated manually with Basic auth below
        }

        public override async Task HandleAsync(AcmePaymentAdviceDto req, CancellationToken ct)
        {
            if (!CallbackAuthenticator.IsValidBasicAuth(
                    HttpContext.Request.Headers.Authorization.ToString(),
                    _options.AdviceUsername,
                    _options.AdvicePassword))
            {
                await Send.UnauthorizedAsync(ct);
                return;
            }

            var raw = await RawBody.ReadAsync(HttpContext, ct);

            try
            {
                await _notificationService.ProcessPaymentAdviceAsync(req, ct, raw);
                await Send.OkAsync(ct);
            }
            catch (ArgumentException ex)
            {
                AddError(ex.Message);
                await Send.ErrorsAsync(400, ct); // malformed: a retry will not help
            }
            catch (PaymentNotFoundException)
            {
                await Send.NotFoundAsync(ct); // non-200 so Acme retries
            }
        }
    }

    internal static class RawBody
    {
        /// <summary>Reads the buffered request body (buffering is enabled in Program.cs).</summary>
        public static async Task<string> ReadAsync(HttpContext context, CancellationToken ct)
        {
            context.Request.Body.Position = 0;
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
            var text = await reader.ReadToEndAsync(ct);
            context.Request.Body.Position = 0;
            return text;
        }
    }
}
