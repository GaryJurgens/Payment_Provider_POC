using FastEndpoints;
using Zapper_Technical_Test.Payments.Application.DTOS.Payments;
using Zapper_Technical_Test.Payments.Application.Interfaces;

namespace Zapper_Technical_Test.Payments.Api.Endpoints.Payments
{
    public sealed class CreatePaymentEndpoint
        : Endpoint<CreatePaymentRequestDto, CreatePaymentResponseDto>
    {
        private readonly IPaymentService _paymentService;

        public CreatePaymentEndpoint(IPaymentService paymentService)
        {
            _paymentService = paymentService;
        }

        public override void Configure()
        {
            Post("/api/payments");
            AllowAnonymous(); // caller authentication is out of scope
        }

        public override async Task HandleAsync(CreatePaymentRequestDto req, CancellationToken ct)
        {
            try
            {
                var response = await _paymentService.CreatePaymentAsync(req, ct);
                await Send.OkAsync(response, ct);
            }
            catch (ArgumentException ex)
            {
                AddError(ex.Message);
                await Send.ErrorsAsync(400, ct);
            }
            catch (InvalidOperationException ex)
            {
                AddError(ex.Message);
                await Send.ErrorsAsync(422, ct);
            }
        }
    }
}
