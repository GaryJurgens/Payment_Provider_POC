using FastEndpoints;
using Zapper_Technical_Test.Payments.Application.DTOS.Reports;
using Zapper_Technical_Test.Payments.Application.Interfaces;

namespace Zapper_Technical_Test.Payments.Api.Endpoints.Reports
{
    public sealed class GetDailyPaymentSummaryEndpoint
        : Endpoint<GetDailyPaymentSummaryRequestDto, DailyPaymentSummaryDto>
    {
        private readonly IDailyPaymentSummaryService _summaryService;

        public GetDailyPaymentSummaryEndpoint(IDailyPaymentSummaryService summaryService)
        {
            _summaryService = summaryService;
        }

        public override void Configure()
        {
            Get("/api/reports/daily-summary");
            AllowAnonymous();
        }

        public override async Task HandleAsync(GetDailyPaymentSummaryRequestDto req, CancellationToken ct)
        {
            var response = await _summaryService.GetSummaryAsync(req.Date, ct);
            await Send.OkAsync(response, ct);
        }
    }
}
