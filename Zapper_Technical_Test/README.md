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
| `Database__InitialiseOnStartup` | `false` in production (use migrations) |
| `Acme__MaxRequestsPerSecond`, `Acme__Max429Retries`, `Acme__MaxRetryAfterSeconds` | Outbound rate limit and 429 handling |
| `Reconciliation__Enabled`, `__IntervalSeconds`, `__StaleAfterSeconds`, `__NotFoundGraceMinutes` | Stale payment reconciler |

## API

- `POST /api/payments` `{ "customerId", "subMerchantId", "amount", "appPaymentId" }` (amount in cents, `appPaymentId` a GUID)
- `GET /api/payments/{paymentId}` and by app payment id (see Swagger/endpoint classes in `Payments.Api`)
- `GET` daily summary (`Payments.Api/Endpoints/Reports`)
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
