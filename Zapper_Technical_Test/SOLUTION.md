# SOLUTION

## 1. Design

Layers (folders in one web project): `Payments.Api` (FastEndpoints, thin) → `Payments.Application` (services, DTOs, callback auth) → `Payments.Infrastructure` (EF Core/PostgreSQL, repositories, domain entities and state rules, DI). IDs are UUID v7 (`Medo.Uuid7`) so primary keys are time-ordered (good index locality).

### Payment flow
1. Validate, then **idempotency on `AppPaymentId`** (unique index; concurrent duplicates lose on the index and get the winner's payment).
2. Load customer, sub-merchant and stored card token; build the Acme request (`CardAcceptorName` is the 40-char positional field: `ZAP*<name>` in 1-23, city 24-36, region 37-38, country 39-40).
3. **Persist the payment (Pending) before calling Acme**, with a generated `TransactionID` that is never regenerated, and a unique 12-digit RRN (`OrderNumber`).
4. Submit. Outcome is read from `ResponseDetail.Code` (`00` = approved), not `TransactionStatus`.
5. Timeout / transport failure / 5xx → status `Unknown`, **never resubmitted under a new TransactionID**. Resolved later by Payment Advice or by **RTTQ**, which runs lazily when the app queries a payment still in `Unknown`/`Processing`.

### Notifications (duplicates, out of order)
- Each callback is processed in one DB transaction: notification row + payment update + payment event.
- Idempotency key: Switch `transactionUUID`; for Payment Advice a derived key (no event id is provided). Unique index on `Notification.ExternalEventId` also covers concurrent duplicates.
- State machine in `PaymentRules`: `Declined`, `Reversed`, `Refunded` are terminal; a late approval advice cannot overwrite a reversal. A reversal/refund arriving before the approval was recorded is accepted. Refunds accumulate in `RefundedAmount` (partial refunds), original `Amount` never changes. Ignored events are still stored (`*.Ignored`) for audit.
- Unknown payment → 404 so Acme redelivers (the callback may have beaten our commit). Bad auth → 401.
- Optimistic concurrency token (`Version`) on payments.

### Acme client
`HttpClient` via `IHttpClientFactory` with `SocketsHttpHandler` (pooled connections, idle timeout 45s < Acme's 60s, max 50 connections, 5s connect timeout), own 30s timeout (distinguishes timeout from caller cancellation), bearer auth from configuration. Acme's limit is 20 req/s; the current code does not rate-limit or retry 429 (see "next steps").

### Acme stub (`AcmeStub/`)
Implements `POST /api/payment`, RTTQ, Payment Advice (Basic auth, resent up to 3 times without 200) and signed Switch webhooks. Behaviour is chosen by amount (table in README): approved, declined 51/05, Processing, 30s+ hang, duplicate advice, delayed advice, same-TransactionID replay, 409 on RRN reuse. Extra fields are added to responses to prove forward compatibility.

## 2. Data model

`Customers`, `StoredCards` (token), `SubMerchants`, `Payments` (current state, Amount/AuthorisedAmount/RefundedAmount as `long` minor units), `PaymentEvents` (append-only lifecycle log: previous/new status, amount, event type, external id), `Notifications` (raw payload, signature validity, processing note), `AcmeRequestLogs` (request/response audit).

- **Current state + event log** instead of event sourcing: simple reads, full history for investigations.
- **Daily summary** (`GET` report endpoint) is computed from `PaymentEvents` so each outcome counts on the day it happened (a refund today of a payment approved last week is today's refund), grouped by sub-merchant and currency. Trade-off: the date is UTC, whereas settlement may need SAST cut-offs.
- Money as `long` minor units, no floating point.
- Schema is created with `EnsureCreated` for the assignment. In production: EF migrations applied by a pipeline step (set `Database__InitialiseOnStartup=false`).
- Evolution: partition `PaymentEvents`/`Notifications` by month, archive raw payloads to S3, add a pre-aggregated `DailySummary` table once volume grows, move to multiple currencies/acquirers by adding an `Acquirer` dimension, add a reconciliation job against the settlement file (`ReconID`).

## 3. AWS deployment

- **Run**: container image in ECR, ECS on Fargate behind an ALB (private subnets, callbacks exposed through the ALB / WAF path rules for `/api/callbacks/*` only), RDS PostgreSQL Multi-AZ. Stub is dev/test only; production `Acme__BaseUrl` points to the real gateway. (EKS would also work; Fargate keeps operations small.)
- **Config & secrets**: all settings are environment variables (`Acme__ApiKey` etc.). In the ECS task definition, non-secret values go in `environment`, secrets in `secrets` referencing **Secrets Manager** (API key, webhook secret, advice credentials, DB password) or SSM Parameter Store. The task role has read access only to those ARNs; rotation is done in Secrets Manager (new tasks pick it up on deploy). Nothing sensitive is in the image or repo.
- **Scaling**: stateless service, scale ECS tasks on CPU and ALB request count; RDS read replica for reporting if needed. Keep total outbound rate under Acme's 20 req/s across *all* tasks (shared limiter, e.g. a queue or token bucket in Redis, and honour `Retry-After`). Idempotency (unique indexes) makes scale-out safe.
- **Graceful shutdown**: ECS sends SIGTERM → ASP.NET stops accepting and drains within `HostOptions.ShutdownTimeout` (35s); `stopTimeout` on the task is set higher (40s), ALB deregistration delay matches. Because the payment row is persisted before the Acme call, a task killed mid-call leaves an `Pending`/`Unknown` payment that RTTQ/advice resolves.
- **Observability**: structured JSON logs to CloudWatch with payment id, TransactionID and RRN as properties; metrics: request rate/latency/error rate per endpoint, Acme call latency and timeout count, payments by status, number of payments stuck in `Unknown`/`Processing` older than N minutes (alarm), notification 401/404 counts, DB connections/CPU; `/health` for ALB and ECS checks; X-Ray/OpenTelemetry traces for the Acme call path; alarms to on-call.

## 4. AI workflow

- **Tools**: Zoo (VS Code agent, Claude Sonnet) for scaffolding and review; GitHub Copilot-style completions for boilerplate.
- **Context**: the assignment PDF (including Appendix A) was read by the agent first; the existing solution was kept and adapted rather than regenerated.
- **Breakdown**: domain/state rules → payment flow → callbacks → reporting → stub → Docker/compose → tests → docs.
- **Delegated**: stub, Docker/compose, test scaffolding, docs draft. **Done by me**: state machine and idempotency decisions, what counts in the daily summary, timeout handling policy.
- **Review**: AI-generated code was checked against Appendix A (found and fixed a guessed `CardAcceptorName` layout that omitted the region and used the wrong widths; found RTTQ was never called and its DTO was empty).
- Artifacts: see `ai/`.

## 5. Validation

- Unit tests (`Payments.Tests`): state transitions (late approval after reversal, partial refunds, duplicate approval), the **Appendix A HMAC worked example**, Basic auth, `CardAcceptorName` positions.
- Manual end-to-end via docker compose using the stub scenarios in the README (approve, decline, duplicate AppPaymentId, duplicate/delayed advice, reversal, refund, 99999 timeout → `Unknown` → RTTQ resolves).
- Rejected/rewritten: guessed card-acceptor layout; assuming `TransactionStatus: Success` means approved.

## 6. Resilience, ordering and error handling

- **Status order** (`PaymentRules`): `Pending → Processing/Unknown → Approved | Declined`, then `Approved → Reversed | PartiallyRefunded → Refunded`. **Declined is final**: a declined payment can never become Approved, Reversed or Refunded, and an approved one can never become Declined. Out-of-order or late notifications are recorded as `*.Ignored` events and logged as warnings, never applied.
- **Rate limit / 429**: `AcmeRateLimitingHandler` queues outbound calls through a token bucket (`Acme__MaxRequestsPerSecond`, default 18 per instance, under Acme's 20 req/s) and retries HTTP 429 honouring `Retry-After` (capped, `Acme__Max429Retries`). Retries reuse the same TransactionID so Acme replays rather than double-processes. If retries are exhausted nothing was processed, so the payment is closed as Declined (`E29`). With N instances, divide the budget per instance or move the limiter to a shared store.
- **Stale payment reconciler**: `StalePaymentReconciler` (hosted service) periodically takes Pending/Processing/Unknown payments not updated for `Reconciliation__StaleAfterSeconds` and resolves them via RTTQ with the original TransactionID. If Acme has no record after `NotFoundGraceMinutes`, the request never arrived and the payment is closed as Declined. Safe on every instance (optimistic concurrency), stops cleanly on shutdown, and a failing pass is logged without killing the loop.
- **Timestamps**: outgoing `MessageDateTime` is SAST (UTC+2), no offset, millisecond precision. Incoming offset-less timestamps are treated as SAST and converted to UTC before being stored (this matters for the daily summary).
- **Error handling / logging**: every Acme call logs TransactionID, status and elapsed time; timeouts, gateway errors, 409 (E09) and 4xx are classified separately; if recording Acme's answer fails the payment is left for the reconciler (logged at Critical); notifications log applied / ignored / duplicate; FastEndpoints' default exception handler converts unexpected exceptions to a logged JSON 500; one request log line per call; bodies and secrets are never logged.

- **Circuit breaker** (`AcmeCircuitBreaker` + `CircuitBreakingAcmePayService` decorator): 5 consecutive failures (timeout, transport error, 5xx; `Acme__CircuitBreakerFailureThreshold`) open the circuit for 30s (`Acme__CircuitBreakerBreakSeconds`). While open, calls fail immediately with `AcmeCircuitOpenException` without touching Acme or tying up connections; after the break one probe request is allowed (half-open) and its result closes or re-opens the circuit. 4xx (incl. 429/409) means Acme is alive and does not count. Because a fail-fast call is never sent, the outcome is certain: the payment is closed as Declined (`E50`) rather than Unknown, and the reconciler skips RTTQ while the circuit is open. State is per process.
- **Concurrent duplicates**: only the request that actually inserted the payment submits it to Acme; losers of the unique-index race return the winner's payment.

## 7. Tests

- Unit: state machine, callback authentication (Appendix A HMAC example), card acceptor name, SAST conversion, 429 retry handler, circuit breaker state machine.
- **Integration against real PostgreSQL** (`PostgresIntegrationTests`): services + repositories + EF against a real database, only Acme faked. Each run creates a throw-away schema (`search_path`), builds the tables from the EF model, and drops the schema afterwards, so existing data is untouched. Connection string: env `ZAPPER_TEST_DB`, else `ConnectionStrings:Default` from `appsettings.json`. If the database is unreachable the tests are skipped unless `REQUIRE_DB_TESTS=1` (use this in CI). Covered: approved/declined persistence, duplicate and concurrent `AppPaymentId`, timeout → Unknown → RTTQ, stale reconciler, duplicate advice, declined never approved, reversal before approval, duplicate switch events and partial refunds, and the daily summary.

## 8. Known gaps / next steps
- Rate limiter and circuit breaker are per instance, not shared across tasks.
- Outbound Acme request/response audit logs are persisted to `AcmeRequestLogs`, and structured application/request/callback diagnostics are batched asynchronously into `ApplicationLogs`.
- EF migrations (`Migrations/`) are included for production (`Database__MigrateOnStartup=true` or CI/CD step); `EnsureCreated` remains available for local Docker demo seeding.
