using FastEndpoints;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;

namespace Zapper_Technical_Test.Payments.Api.Endpoints.Payments
{
    public sealed class GetPaymentStatusEndpoint
        : Endpoint<GetPaymentStatusRequestDto, PaymentStatusResponseDto>
    {
        private readonly IPaymentStatusService _statusService;

        public GetPaymentStatusEndpoint(IPaymentStatusService statusService)
        {
            _statusService = statusService;
        }

        public override void Configure()
        {
            Get("/api/payments/{PaymentId}");
            AllowAnonymous();
        }

        public override async Task HandleAsync(GetPaymentStatusRequestDto req, CancellationToken ct)
        {
            var response = await _statusService.GetStatusAsync(req.PaymentId, ct);

            if (response is null)
            {
                await Send.NotFoundAsync(ct);
                return;
            }

            await Send.OkAsync(response, ct);
        }
    }
}
