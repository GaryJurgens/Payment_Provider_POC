using FastEndpoints;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;

namespace Zapper_Technical_Test.Payments.Api.Endpoints.Payments
{
    public sealed class GetPaymentStatusByAppPaymentIdEndpoint
        : Endpoint<GetPaymentStatusByAppPaymentIdRequestDto, PaymentStatusResponseDto>
    {
        private readonly IPaymentStatusService _statusService;

        public GetPaymentStatusByAppPaymentIdEndpoint(IPaymentStatusService statusService)
        {
            _statusService = statusService;
        }

        public override void Configure()
        {
            Get("/api/payments/by-app-payment-id/{AppPaymentId}");
            AllowAnonymous();
        }

        public override async Task HandleAsync(
            GetPaymentStatusByAppPaymentIdRequestDto req, CancellationToken ct)
        {
            try
            {
                var response = await _statusService.GetStatusByAppPaymentIdAsync(req.AppPaymentId, ct);

                if (response is null)
                {
                    await Send.NotFoundAsync(ct);
                    return;
                }

                await Send.OkAsync(response, ct);
            }
            catch (ArgumentException ex)
            {
                AddError(ex.Message);
                await Send.ErrorsAsync(400, ct);
            }
        }
    }
}
