
## Further reading

1. [`Veridian_Payments/SOLUTION.md`](Veridian_Payments/SOLUTION.md) describes
   the requirements, architecture, payment flow, testing, and operational
   trade-offs.
2. [`docs/Design_Rationale.md`](docs/Design_Rationale.md) explains the main
   design decisions and their risks.
3. [`docs/AI_Code_Use_Rationale.md`](docs/AI_Code_Use_Rationale.md) explains
   the AI-assisted workflow and how engineering review remained under my
   control.


# Veridian Payments Integration Service

Veridian Payments is a self-directed portfolio proof of concept (POC) for a
merchant payment integration. It began with a technical brief and has been
developed into a product-style engineering exercise: define payment risks,
design the flow, implement the controls, and test the failure cases.

**Veridian Pay** and **Acme Pay** are fictional. Acme is represented by a local
stub, not a real payment network. This repository demonstrates design and
implementation skills; it is not a production payment service.

## The problem this POC explores

A merchant application asks Veridian Pay to charge a customer's stored card
through Acme Pay. The service creates a payment order, submits it to the
provider, accepts later notifications, and exposes the payment's status.

The challenge is preserving correctness when requests are retried, callbacks
are repeated or arrive out of order, and a provider timeout leaves the result
uncertain. A timeout does not prove that a charge failed. Sending the payment
again with a new transaction identity could create a second charge.

## Payment flow and design choices

1. Validate the merchant request and load the referenced customer, stored card,
   and sub-merchant.
2. Use `AppPaymentId` as the business idempotency key. A database uniqueness
   constraint protects against concurrent duplicate requests.
3. Persist a payment order with a stable provider transaction ID and retrieval
   reference before making the external call.
4. Submit the request and record the provider result. Keep timeouts in an
   uncertain state until a callback or Real Time Transaction Query (RTTQ)
   resolves the original transaction.
5. Apply callbacks through explicit lifecycle rules and retain payment events
   for audit and reporting.

The API uses **FastEndpoints** to keep each HTTP use case focused. Application
services own payment workflows; infrastructure code owns PostgreSQL, provider
communication, and operational controls. This separation keeps transport
details out of the payment rules and makes the behaviour easier to test.

**UUID version 7 (UUIDv7)** provides approximately time-ordered internal IDs,
which can improve database index locality and avoids a central ID service.
UUIDv7 is not the idempotency mechanism: business keys and event IDs have
database uniqueness constraints, and payment transitions are validated
separately.

**Payment Advice and Switch callbacks have different roles.** Payment Advice
reports the provider's payment outcome. Switch sends later reversal and refund
events, which can arrive more than once or before an earlier event is recorded.
The service authenticates each callback, correlates it to the payment, and
applies only valid transitions. Keeping these paths distinct reflects the
provider contract and makes later financial corrections auditable.

## Risks, controls, and trade-offs

| Risk | Control in this POC | Benefit and remaining limit |
|---|---|---|
| Duplicate merchant submissions | `AppPaymentId` lookup and database unique index | Returns one logical payment; caller authentication is outside this POC |
| Provider accepted a request but response was lost | Persist before submission; retain the transaction ID; reconcile with RTTQ | Avoids treating a timeout as a decline; reconciliation still depends on provider availability |
| Duplicate or out-of-order callbacks | Unique event IDs, transactional persistence, explicit state rules | Preserves a consistent lifecycle; production operations still need alerting |
| Forged callback | Basic authentication for Payment Advice; HMAC signature for Switch | Verifies callback origin; key rotation and ingress controls remain production work |
| Provider outage or slow responses | Circuit breaker and bounded request timeout | Fails fast during outages; breaker state is local to one process |
| Provider quota exceeded | Token-bucket limiter configured at 18 requests/second per process; bounded HTTP 429 retries using `Retry-After` | Reduces bursts and retry storms; multi-instance deployments need an account-wide limit |
| Poor auditability | Payment events, notifications, and provider diagnostics in PostgreSQL | Supports investigation and summaries; retention and data-minimisation policies need production review |

These controls reduce risk; they do not prove the system is ready to process
real money. Production use would require a verified provider idempotency
contract, caller authentication, shared rate limiting, security review,
operational monitoring, capacity testing, and recovery procedures.

## What the project demonstrates

- Validating payment inputs and referenced records before creating provider
  work.
- Modeling payment orders, stable provider references, idempotency, and
  lifecycle transitions.
- Handling approvals, declines, reversals, partial refunds, duplicate events,
  and uncertain outcomes.
- Applying callback authentication and HMAC signature validation.
- Using PostgreSQL transactions, unique constraints, and Entity Framework Core.
- Protecting outbound calls with a circuit breaker, rate limiting, and bounded
  retries.
- Testing service behaviour with unit tests and a local provider/database
  integration environment.
- Describing a possible AWS deployment without claiming that it has been
  deployed.

## Exercising complex behaviour

The local Acme stub makes scenarios repeatable:

| Scenario | Demonstration |
|---|---|
| Approved or declined payment | Provider response codes determine the outcome |
| Duplicate request | Reuse an `AppPaymentId` and confirm no second provider submission |
| Duplicate callback | Re-deliver Payment Advice and confirm idempotent processing |
| Invalid callback credentials | Reject Basic credentials or an invalid Switch signature |
| Reversal or refund | Send a signed Switch event and validate the payment transition |
| Provider timeout | Preserve an uncertain payment and reconcile it with RTTQ |
| Synthetic request replay | Replay cases in `TestData/synthetic_test_data.json` |

Live integration tests exercise the API, stub, and PostgreSQL container over
HTTP. They do not connect to a real acquirer.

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


