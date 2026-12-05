using FastEndpoints;
using Veridian_Payments.Payments.Application.DTOS.Reports;
using Veridian_Payments.Payments.Application.Interfaces;

namespace Veridian_Payments.Payments.Api.Endpoints.Reports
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
            var date = req.Date == default
                ? DateOnly.FromDateTime(DateTime.UtcNow)
                : req.Date;

            var response = await _summaryService.GetSummaryAsync(date, ct);
            await Send.OkAsync(response, ct);
        }
    }
}
