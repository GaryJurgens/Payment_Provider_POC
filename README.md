# Veridian Payments Integration Service

This project began as a technical assignment. I have reshaped it into a
detailed portfolio project that shows how I approach a complex payment
integration: clarify the requirements, design for failure, validate each
transition, and prove the behaviour with repeatable tests.

**Veridian Pay** and **Acme Pay** are fictional. The provider is represented by
a local stub, not a real payment network. The project is an engineering
demonstration, not a production payment service.

## What I set out to build

The scenario is a merchant application asking Veridian Pay to charge a
customer's stored card through Acme Pay. The service must create and track
payment orders, handle provider responses and callbacks, and give the merchant
a reliable status.

The difficult part is not sending the first request. It is keeping the payment
correct when requests are repeated, messages arrive late, the provider is
unavailable, or the service times out without knowing whether a charge went
through. I designed the project to explore those cases, not just the happy
path.

## What this project demonstrates

- **Idempotency:** `AppPaymentId` identifies a logical payment. A retry returns
  the existing payment instead of creating another charge. A database unique
  constraint also protects against concurrent requests.
- **Payment orders and references:** the service creates a durable payment
  record before calling Acme and keeps the same transaction ID for provider
  requests and later reconciliation. It also generates a unique retrieval
  reference number.
- **Input validation:** payment requests require valid customer, sub-merchant,
  amount, and `AppPaymentId` values. Referenced customer and sub-merchant
  records must exist. Channels are restricted to `App`, `Web`, or `POS`.
  Invalid requests and missing records receive explicit errors.
- **Payment lifecycle rules:** approved, declined, reversed, and refunded
  states are guarded against duplicate and out-of-order events. Partial refunds
  keep the original payment amount intact.
- **Callback verification:** Payment Advice uses Basic authentication. Switch
  webhooks use a hash-based message authentication code (HMAC) signature.
- **Failure handling:** timeouts leave a payment in an uncertain state rather
  than assuming failure. A later callback or Real Time Transaction Query
  (RTTQ) can resolve it using the original transaction ID.
- **Resilience and operations:** the service includes a circuit breaker,
  rate limiting with bounded retries, health checks, structured logging, and
  graceful shutdown.
- **Auditable data:** PostgreSQL stores current payment state, lifecycle
  events, notifications, and provider diagnostics. A daily summary endpoint
  reports payment activity.

## Project requirements

The service is designed to:

- Create a payment from a merchant request and return its current status.
- Retrieve status by either the service payment ID or the merchant's
  `AppPaymentId`.
- Send a correctly formed request to the provider, including a stable
  transaction ID, order number, amount, currency, customer, and sub-merchant
  details.
- Accept Payment Advice and Switch callbacks, verify their credentials, and
  apply each event safely.
- Preserve payment and event history in PostgreSQL and produce daily payment
  summaries.
- Run locally with a containerised API, provider stub, and database.

The project uses .NET 8, FastEndpoints, Entity Framework Core, and PostgreSQL.
Its requirements also include repeatable tests for normal outcomes, invalid
input, duplicate and out-of-order events, and uncertain provider results.

## Exercising complex behaviour

The integration tests start the API, a local Acme stub, and a real PostgreSQL
container. They exercise the service over HTTP and verify persisted results.
This is a live local integration environment; it does not connect to a real
acquirer.

The stub makes provider outcomes repeatable. Its scenarios include:

| Scenario | Example |
|---|---|
| Approved or declined payment | The stub returns approval or decline codes |
| Duplicate request | Reuse an `AppPaymentId` and confirm the same payment is returned |
| Duplicate callback | Deliver Payment Advice more than once |
| Invalid callback credentials | Confirm unauthenticated callbacks are rejected |
| Reversal | Send a signed Switch event and verify the payment state |
| Provider timeout | Leave a payment uncertain, then reconcile it with RTTQ |
| Synthetic request replay | Replay payment cases from `TestData/synthetic_test_data.json` |

Unit tests also cover payment-state transitions, callback authentication,
circuit-breaker behaviour, and timestamp conversion.

## Solution structure

- `Veridian_Payments/Payments.Api`: FastEndpoints HTTP API.
- `Veridian_Payments/Payments.Application`: payment workflows, validation,
  callback authentication, and application services.
- `Veridian_Payments/Payments.Infrastructure`: PostgreSQL persistence,
  Entity Framework Core, logging, provider controls, and hosting services.
- `Veridian_Payments/AcmeStub`: local provider simulator and callback controls.
- `Veridian_Payments/Payments.Tests`: focused unit tests.
- `Veridian_Payments/Payments.LiveTests`: API, stub, and PostgreSQL integration
  tests.

## Run locally

From `Veridian_Payments`, start the API, stub, and database:

```sh
docker compose up --build
```

The live integration tests use Testcontainers and require Docker. The test
script is available as `run-tests.ps1` for PowerShell. See
[`Veridian_Payments/SOLUTION.md`](Veridian_Payments/SOLUTION.md) for
configuration, test, and database inspection instructions.

## Further reading

1. [`Veridian_Payments/SOLUTION.md`](Veridian_Payments/SOLUTION.md) describes
   the requirements, architecture, payment flow, testing, and operational
   trade-offs.
2. [`docs/Design_Rationale.md`](docs/Design_Rationale.md) explains the main
   design decisions.
3. [`docs/AI_Code_Use_Rationale.md`](docs/AI_Code_Use_Rationale.md) explains
   how I used AI as an assistant while keeping engineering decisions and
   review under my control.
