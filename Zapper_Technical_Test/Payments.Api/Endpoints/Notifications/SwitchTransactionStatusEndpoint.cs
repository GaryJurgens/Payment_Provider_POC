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
    /// Acme Switch webhook for reversals and refunds.
    /// Signature: Base64(HMAC-SHA256(rawBody)) in the x-signature header.
    /// </summary>
    public sealed class SwitchTransactionStatusEndpoint : Endpoint<AcmeTransactionStatusDto>
    {
        private readonly IPaymentNotificationService _notificationService;
        private readonly AcmeCallbackOptions _options;

        public SwitchTransactionStatusEndpoint(
            IPaymentNotificationService notificationService,
            IOptions<AcmeCallbackOptions> options)
        {
            _notificationService = notificationService;
            _options = options.Value;
        }

        public override void Configure()
        {
            Post("/api/callbacks/switch");
            AllowAnonymous(); // authenticated by signature below
        }

        public override async Task HandleAsync(AcmeTransactionStatusDto req, CancellationToken ct)
        {
            var raw = await RawBody.ReadAsync(HttpContext, ct);

            // The signature covers the exact raw bytes, not the re-serialised DTO.
            if (!CallbackAuthenticator.IsValidSwitchSignature(
                    Encoding.UTF8.GetBytes(raw),
                    HttpContext.Request.Headers["x-signature"].ToString(),
                    _options.SwitchSecret))
            {
                await Send.UnauthorizedAsync(ct);
                return;
            }

            try
            {
                await _notificationService.ProcessTransactionStatusAsync(req, ct, raw);
                await Send.OkAsync(ct);
            }
            catch (ArgumentException ex)
            {
                AddError(ex.Message);
                await Send.ErrorsAsync(400, ct);
            }
            catch (PaymentNotFoundException)
            {
                // Possibly out of order: non-200 makes Acme retry later.
                await Send.NotFoundAsync(ct);
            }
        }
    }
}
