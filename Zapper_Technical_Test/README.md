# Zapper Payments Integration Service

.NET 8 · FastEndpoints · EF Core (PostgreSQL) · Medo.Uuid7 · Acme Pay stub. Design and AWS notes: [SOLUTION.md](SOLUTION.md).

## Run locally (Docker)

```
docker compose up --build
```

| Service  | URL                    |
|----------|------------------------|
| API      | http://localhost:5000  |
| Acme stub| http://localhost:5100  |
| Postgres | localhost:5432         |

The schema and seed data (2 sub-merchants, 2 customers with stored card tokens) are created on startup.

Seed IDs: customer Alice `11111111-1111-7111-8111-111111111111`, Bob `22222222-2222-7222-8222-222222222222`;
sub-merchant Cafe del Sol `aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa`, Book Nook `bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb`.

## Run without Docker

Start Postgres, then (three terminals):

```
dotnet run --project AcmeStub --urls http://localhost:5100        # set ACME_ADVICE_URL / ACME_WEBHOOK_URL to the API's URL
dotnet run --urls http://localhost:5000                           # set Acme__* / AcmeCallbacks__* env vars
dotnet test Payments.Tests
```

## Tests

```
dotnet test Payments.Tests
```

Integration tests run against a real PostgreSQL in a throw-away schema that is dropped afterwards (existing data is not touched). They use `ZAPPER_TEST_DB` if set, otherwise `ConnectionStrings:Default` from `appsettings.json`. Set `REQUIRE_DB_TESTS=1` to fail instead of skipping when the database is unreachable.

> Do not commit database passwords: keep the real connection string in `ZAPPER_TEST_DB` / `ConnectionStrings__Default` or `dotnet user-secrets`, not in `appsettings.json`.

## Configuration (environment variables)

| Variable | Purpose |
|---|---|
| `ConnectionStrings__Default` | PostgreSQL connection string |
| `Acme__BaseUrl`, `Acme__MerchantId`, `Acme__ApiKey`, `Acme__TimeoutSeconds` | Acme client |
| `AcmeCallbacks__AdviceUsername` / `AdvicePassword` | Basic auth for Payment Advice |
| `AcmeCallbacks__SwitchSecret` | HMAC secret for the Transaction Status webhook |
| `Database__InitialiseOnStartup` | `false` in `appsettings.Production.json` (disables demo seeding) |
| `Database__MigrateOnStartup` | `true` to apply EF Core migrations on startup (default `false`) |
| `AwsSecretsManager__Region` | AWS region (optional on EC2; defaults to IMDSv2 / `AWS_REGION`) |
| `AwsSecretsManager__SecretId` | Secret name/ARN (or comma-separated list) with JSON config keys |
| `AwsSecretsManager__RdsSecretId` | Optional AWS RDS-managed secret mapped to `ConnectionStrings:Default` |
| `AwsSecretsManager__RdsDatabaseName` | Optional DB name override when using `RdsSecretId` |
| `AwsSecretsManager__ReloadIntervalMinutes` | Background secret refresh interval in minutes (`0` = startup only) |
| `Shutdown__TimeoutSeconds`, `__DrainGraceSeconds`, `__RejectNewRequestsDuringShutdown`, `__RetryAfterSeconds` | Soft/hard shutdown draining and 503 rejection during drain |
| `DatabaseLogging__Enabled`, `__MinimumLevel`, `__BatchSize`, `__FlushIntervalMilliseconds`, `__QueueCapacity` | Batched persistence of structured logs to PostgreSQL `ApplicationLogs` |
| `Acme__MaxRequestsPerSecond`, `Acme__Max429Retries`, `Acme__MaxRetryAfterSeconds` | Outbound rate limit and 429 handling |
| `Reconciliation__Enabled`, `__IntervalSeconds`, `__StaleAfterSeconds`, `__NotFoundGraceMinutes` | Stale payment reconciler |

## Deploy on AWS EC2 with AWS Secrets Manager

1. **Create the secret in AWS Secrets Manager** (e.g. `zapper/prod/payments`) with JSON keys (either nested or `__`-delimited):

   ```json
   {
     "ConnectionStrings__Default": "Host=<rds-endpoint>;Port=5432;Database=zapper_payments;Username=<user>;Password=<password>;SSL Mode=Require",
     "Acme__BaseUrl": "https://api.acmepay.example.com",
     "Acme__MerchantId": "<merchant-guid>",
     "Acme__ApiKey": "<acme-bearer-token>",
     "AcmeCallbacks__AdviceUsername": "<advice-user>",
     "AcmeCallbacks__AdvicePassword": "<advice-password>",
     "AcmeCallbacks__SwitchSecret": "<hmac-secret>"
   }
   ```

   Alternatively, set `AwsSecretsManager__RdsSecretId` to an RDS-managed secret and `AwsSecretsManager__RdsDatabaseName` to build `ConnectionStrings:Default` with `SSL Mode=Require` automatically.

2. **Attach an IAM Instance Profile** to the EC2 instance using [`deploy/ec2/iam-secrets-policy.json`](deploy/ec2/iam-secrets-policy.json) (no static AWS keys required; credentials and region are resolved from IMDSv2).
3. **Run migrations** (`dotnet ef database update` from CI/CD or set `Database__MigrateOnStartup=true`).
4. **Run the service** behind an ALB or Nginx reverse proxy (`X-Forwarded-For` / `X-Forwarded-Proto` are enabled):
   - **systemd**: publish with `dotnet publish -c Release -o /opt/zapper-payments` and install [`deploy/ec2/zapper-payments.service`](deploy/ec2/zapper-payments.service).
   - **Docker on EC2**:
     ```bash
     docker run -d -p 8080:8080 \
       -e ASPNETCORE_ENVIRONMENT=Production \
       -e AwsSecretsManager__Region=af-south-1 \
       -e AwsSecretsManager__SecretId=zapper/prod/payments \
       zapper-payments
     ```
   - Point ALB / health checks at `/health` (DB readiness; immediately returns `503` when draining) or `/health/live` (process liveness).
   - **Soft vs hard shutdown**: on `SIGTERM`, `/health` returns `503`, new non-health requests fail fast with `503` (`Retry-After` + `Connection: close`), and in-flight requests drain for up to `Shutdown__TimeoutSeconds` (default `35s`). On forced/hard shutdown (timeout expiry or `SIGKILL`), any in-flight payment was already persisted as `Pending`/`Unknown` before calling Acme and is reconciled on restart by `StalePaymentReconciler` via RTTQ.
   - **Database audit & diagnostic logging**: outbound Acme `Payment` and `Rttq` calls (payloads, message IDs, HTTP status, latency, errors) are persisted to `AcmeRequestLogs`; structured application, request, rejected callback (`401`/`400`/`404`), and shutdown logs are batched asynchronously into `ApplicationLogs` with secret redaction.

## API

- `POST /api/payments` `{ "customerId", "subMerchantId", "amount", "appPaymentId" }` (amount in cents, `appPaymentId` a GUID)
- `GET /api/payments/{paymentId}` and by app payment id (see Swagger/endpoint classes in `Payments.Api`)
- `GET /api/reports/daily-summary?date=YYYY-MM-DD` (defaults to today UTC when `date` is omitted; grouped by sub-merchant and currency)
- Callbacks: `POST /api/callbacks/payment-advice` (Basic), `POST /api/callbacks/switch` (`x-signature`)
- `GET /health`

## Demo scenarios (stub behaviour is driven by the amount, in cents)

| Amount | Scenario |
|---|---|
| any other | Approved (00) + advice after 1s |
| 5100 / 505 | Declined 51 / 05 |
| 22222 | Approved, advice delivered twice (duplicate) |
| 33333 | Approved, advice delayed 8s (trigger a reversal first to test out-of-order) |
| 77777 | Acme answers `Processing`, resolves after 5s (advice, or RTTQ on status query) |
| 99999 | Acme hangs 35s: client times out at 30s, payment is `Unknown`, later resolved by advice or RTTQ |

Same `appPaymentId` twice returns the same payment. Reversal / refund (stub control endpoints):

```
curl -X POST http://localhost:5100/stub/reversal/<rrn>
curl -X POST "http://localhost:5100/stub/refund/<rrn>?amount=500"   # partial refund
curl -X POST "http://localhost:5100/stub/advice/<rrn>?times=3"       # duplicate advice
```

The RRN is on the payment (first 12 chars of OrderNumber) and in the stub logs.
