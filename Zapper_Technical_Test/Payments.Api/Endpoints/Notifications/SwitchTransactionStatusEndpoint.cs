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
        private readonly IOptionsMonitor<AcmeCallbackOptions> _options;
        private readonly ILogger<SwitchTransactionStatusEndpoint> _logger;

        public SwitchTransactionStatusEndpoint(
            IPaymentNotificationService notificationService,
            IOptionsMonitor<AcmeCallbackOptions> options,
            ILogger<SwitchTransactionStatusEndpoint> logger)
        {
            _notificationService = notificationService;
            _options = options;
            _logger = logger;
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
            var options = _options.CurrentValue;
            if (!CallbackAuthenticator.IsValidSwitchSignature(
                    Encoding.UTF8.GetBytes(raw),
                    HttpContext.Request.Headers["x-signature"].ToString(),
                    options.SwitchSecret))
            {
                _logger.LogWarning(
                    "Switch callback rejected (401 Unauthorized: invalid signature) for TransactionUUID {TransactionUuid} RRN {Rrn}",
                    req.TransactionUUID, req.Rrn);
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
                _logger.LogWarning(ex,
                    "Switch callback rejected (400 Bad Request) for TransactionUUID {TransactionUuid}: {Reason}",
                    req.TransactionUUID, ex.Message);
                AddError(ex.Message);
                await Send.ErrorsAsync(400, ct);
            }
            catch (PaymentNotFoundException)
            {
                // Possibly out of order: non-200 makes Acme retry later.
                _logger.LogWarning(
                    "Switch callback deferred (404 Not Found) for TransactionUUID {TransactionUuid} RRN {Rrn}; Acme will retry",
                    req.TransactionUUID, req.Rrn);
                await Send.NotFoundAsync(ct);
            }
        }
    }
}
