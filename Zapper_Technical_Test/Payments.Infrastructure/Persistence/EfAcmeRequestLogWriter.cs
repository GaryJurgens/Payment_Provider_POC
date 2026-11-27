using Microsoft.EntityFrameworkCore;
using Zapper_Technical_Test.Payments.Application.Interfaces;
using Zapper_Technical_Test.Payments.Infrastructure.Domain.Entities;

namespace Zapper_Technical_Test.Payments.Infrastructure.Persistence
{
    public sealed class EfAcmeRequestLogWriter : IAcmeRequestLogWriter
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<EfAcmeRequestLogWriter> _logger;

        public EfAcmeRequestLogWriter(
            IServiceScopeFactory scopeFactory,
            ILogger<EfAcmeRequestLogWriter> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public async Task WriteAsync(AcmeRequestAuditEntry entry, CancellationToken cancellationToken = default)
        {
            try
            {
                using var persistCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await using var scope = _scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ZapperDBContext>();

                var paymentId = entry.PaymentId ?? AcmeAuditScope.CurrentPaymentId;
                if ((!paymentId.HasValue || paymentId.Value == Guid.Empty) &&
                    Guid.TryParse(entry.TransactionId, out var transactionId))
                {
                    paymentId = await db.Payments
                        .AsNoTracking()
                        .Where(p => p.AcmeTransactionId == transactionId)
                        .Select(p => (Guid?)p.PaymentId)
                        .FirstOrDefaultAsync(persistCts.Token)
                        .ConfigureAwait(false);
                }

                if (!paymentId.HasValue || paymentId.Value == Guid.Empty)
                {
                    return;
                }

                db.AcmeRequestLogs.Add(new AcmeRequestLog
                {
                    AcmeRequestLogId = Medo.Uuid7.NewGuid(),
                    PaymentId = paymentId.Value,
                    RequestType = entry.RequestType,
                    RequestMessageId = entry.RequestMessageId,
                    ResponseMessageId = entry.ResponseMessageId,
                    HttpStatusCode = entry.HttpStatusCode,
                    RequestPayload = entry.RequestPayload,
                    ResponsePayload = entry.ResponsePayload,
                    ErrorMessage = entry.ErrorMessage,
                    DurationMilliseconds = entry.DurationMilliseconds,
                    CreatedAtUtc = DateTime.UtcNow
                });

                await db.SaveChangesAsync(persistCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to persist AcmeRequestLog for {RequestType} (TransactionID {TransactionId})",
                    entry.RequestType, entry.TransactionId);
            }
        }
    }
}
