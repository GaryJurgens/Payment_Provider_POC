# Design Decisions

## Purpose

This document explains the main design decisions in the Zapper payment service, why they were chosen, their benefits, and their trade-offs.

## Architecture

The solution is separated into three main layers:

- **Payments.Api** — FastEndpoints, middleware, authentication, request buffering, health checks, and HTTP responses.
- **Payments.Application** — payment workflows, DTOs, interfaces, validation, reconciliation, and payment-state behavior.
- **Payments.Infrastructure** — EF Core, repositories, database entities, ACME integration, logging, rate limiting, circuit breaking, and hosted services.

### Why

Each layer has a clear responsibility and can change independently.

### Benefits

- HTTP concerns do not leak into payment logic.
- Application services can be tested without an HTTP server.
- Database and gateway implementations can be replaced behind interfaces.
- External ACME contracts are separated from internal database entities.

### Trade-off

The design requires more interfaces, DTOs, and mapping code than a single-layer implementation.

## Dependency Inversion

Application code depends on abstractions such as `IPaymentService`, `IPaymentRepository`, `IUnitOfWork`, and `IAcmePayService`.

### Why

EF Core and ACME are implementation details. The payment workflow should not be coupled directly to them.

### Benefits

- Easier unit testing.
- Gateway decorators can add resilience without changing payment logic.
- Infrastructure can be replaced independently.

## HTTP Context and Middleware

`HttpContext` is used at the HTTP boundary, mainly by middleware and endpoints. It is not passed into the payment services.

It is used for:

- Request method, path, status, duration, and trace ID logging.
- Enabling request buffering for signed callbacks.
- Returning `503` during graceful shutdown.
- Resolving request-scoped services through `RequestServices`.

### Why

`HttpContext` belongs to ASP.NET request processing. Passing it into application services would couple business logic to ASP.NET.

### Benefits

- Application services remain framework-independent.
- Middleware owns HTTP response and request concerns.
- The shutdown tracker can be tested without constructing an `HttpContext`.

## Payment Creation Idempotency

`AppPaymentId` is used as the payment-creation idempotency key.

The service first searches for an existing payment. The database also has a unique index on `AppPaymentId` to protect against concurrent requests.

### Why

Clients and networks can retry a request after a timeout or lost response.

### Benefits

- The same request does not create multiple payments.
- Concurrent duplicates are protected by the database.
- No distributed lock is required.

### Trade-off

The caller must reuse the same `AppPaymentId` for a retry. Reusing the ID with different payment details should be treated as a conflict in a future enhancement.

## Persist Before Calling ACME

The payment is saved as `Pending` before submitting it to ACME. The local `AcmeTransactionId` is generated once and stored before the external call.

### Why

A timeout does not prove that ACME did not process the payment. The local system must retain the transaction identifier so that it can query or match the eventual result.

### Benefits

- Prevents losing the ACME correlation ID.
- Supports RTTQ and callbacks after uncertain outcomes.
- Avoids resubmitting the same business payment with a new transaction ID.

## Stable TransactionID

`AcmeTransactionId` identifies the same payment throughout submission, callback processing, reconciliation, logging, and support investigation.

It is different from `AppPaymentId`:

- `AppPaymentId` — client/payment-creation idempotency key.
- `AcmeTransactionId` — gateway correlation and transaction identifier.

## RRN Design

A 12-digit Retrieval Reference Number is generated for each payment and protected by a unique database index.

### Why

The RRN is required by the gateway and is used to locate payments from callbacks and reconciliation requests.

### Benefits

- Supports account-level uniqueness.
- Provides a second payment lookup key.
- Database uniqueness detects collisions.

## Payment Channels

The request accepts `App`, `Web`, or `POS`. A missing or blank value defaults to `App`. Invalid values are rejected before the ACME request is sent.

The selected channel is placed in the ACME message header.

### Why

The channel describes the origin of the payment but should not change core payment-state rules.

### Benefits

- Simple and backward-compatible API behavior.
- Validation happens before gateway submission.
- ACME receives a consistent channel value.

### Trade-off

The channel is currently a string and is not stored on the payment entity. An enum or value object would provide stronger type safety if channel-specific rules grow.

## Payment State Machine

Payment state changes are centralized in `PaymentRules` and entity methods such as `TryTransition`, `TryApplyReversal`, and `TryApplyRefund`.

Typical lifecycle:

```text
Pending -> Processing / Unknown -> Approved or Declined
Approved -> Reversed
Approved -> PartiallyRefunded -> Refunded
```

### Why

Gateway responses and callbacks can arrive out of order or more than once.

### Benefits

- Invalid transitions are rejected consistently.
- Late approvals cannot overwrite final states.
- Reversals and refunds follow explicit rules.
- Partial refunds are supported without modifying the original amount.

## Payment Events Design

`PaymentEvent` is an append-only history of meaningful payment changes and gateway-related outcomes.

Each event records:

- Payment ID
- Event type
- Previous status
- New status
- Amount
- Currency
- Optional external event ID
- Event time from the gateway or application
- Record time when the event was stored

`PaymentEventFactory` creates events consistently and converts incoming ACME SAST timestamps to UTC.

### Why an append-only event history was chosen

The current payment row represents the latest state, but it does not explain how that state was reached. Payment events provide the historical record.

### Benefits

- Auditability and operational investigation.
- Clear state-transition history.
- Daily reporting can aggregate events.
- Callback and ACME outcomes can be correlated with external IDs.
- Invalid or late notifications can be recorded as ignored events rather than silently discarded.

### Event atomicity

For callbacks, the notification record, payment update, and payment event are committed in one database transaction.

### Why

The system must not record a payment change without its corresponding notification, or record a notification without applying or recording its outcome.

### Benefits

- Prevents partial callback processing.
- Makes retries safe.
- Keeps audit history and current state consistent.

### Idempotent event processing

- Switch events use the provider's `TransactionUUID` as the external event ID.
- Payment Advice does not provide a unique event ID, so a stable key is derived from identifying fields such as transaction ID, request type, response status/code, and RRN.
- `Notification.ExternalEventId` has a unique database index.

### Why

External providers may deliver the same callback repeatedly, and two duplicate deliveries may be processed concurrently.

### Benefits

- Already-processed events are ignored.
- Database uniqueness protects the race between two workers.
- A failed transaction can be retried by the provider.

### Ignored events

If a callback is duplicated, late, invalid for the current state, or fails validation against payment data, the result can be recorded with an ignored event suffix and a processing note.

### Why

Ignoring a state change does not mean the event should disappear. It may be important for audit and troubleshooting.

## Notification Storage

Incoming notifications are stored with their external event ID, type, raw or serialized payload, authentication result, processing status, and timestamps.

### Benefits

- Supports duplicate detection.
- Preserves evidence for support and investigation.
- Makes callback processing observable.

### Trade-off

Payload retention must be reviewed for sensitive card or personal data, and retention policies should be applied in production.

## Gateway Integration

ACME has dedicated request and response DTOs and is accessed through `IAcmePayService`.

### Why

The gateway contract should not be spread through application and database code.

### Benefits

- Explicit integration boundary.
- Easier gateway stubbing and testing.
- Gateway response mapping is centralized.

## Timeout and Unknown Outcomes

Timeouts, cancellation during a gateway call, and relevant `5xx` responses result in an `Unknown` outcome rather than an immediate retry with a new transaction ID.

### Why

The request may have reached ACME even when the caller did not receive a response.

### Benefits

- Reduces duplicate charges.
- Allows RTTQ and callbacks to resolve the payment.
- Preserves the original gateway transaction identity.

## Circuit Breaker and Rate Limiting

The ACME integration uses rate limiting and a circuit breaker.

### Rate limiting

Requests are restricted to remain below the gateway account limit, with a bounded queue.

### Circuit breaker

Repeated timeouts, transport failures, and server failures open the circuit. A half-open probe tests recovery. Ordinary client errors are not treated as infrastructure failure.

### Benefits

- Avoids overwhelming ACME.
- Prevents wasted threads and repeated failing requests.
- Makes gateway failure fast and predictable.

### Trade-off

The current state is process local. A distributed limiter and breaker would be needed for strict account-wide coordination across many replicas.

## Callback Authentication and Raw Body Handling

Callbacks are authenticated at the API boundary. Callback request buffering is enabled so the exact raw body can be read after request binding.

### Why

Signature verification must use the exact bytes received from the provider.

### Benefits

- Protects notification endpoints from unauthorized callers.
- Allows DTO binding and signature verification to coexist.

## Logging and Tracing

Request logging records method, path, status, duration, and trace ID. Request bodies and secrets are not logged by general request logging.

### Why

Operational diagnostics are needed without exposing payment or credential data.

### Benefits

- Useful performance and failure diagnostics.
- Reduced risk of sensitive-data leakage.
- Trace IDs support cross-service investigation.

## Graceful Shutdown

`InFlightRequestTracker` tracks active requests. Shutdown marks the application as draining, rejects new non-health traffic with `503`, and waits for active requests to complete.

### Why

Containers and orchestrators need time to drain work before termination.

### Benefits

- Reduces interrupted payments.
- Gives callback and payment operations time to finish.
- Health checks can report draining state.

## Reconciliation

`StalePaymentReconciler` finds old `Pending`, `Processing`, and `Unknown` payments and queries ACME using the existing transaction ID.

### Why

External calls can have uncertain outcomes, and callbacks may be delayed or lost.

### Benefits

- Provides eventual consistency.
- Recovers from process crashes and gateway timeouts.
- Avoids requiring the original HTTP request to remain alive.

## Optimistic Concurrency

`Payment.Version` is used as an optimistic concurrency token.

### Why

Multiple callbacks or reconciliation workers can attempt to update the same payment.

### Benefits

- Detects stale updates.
- Avoids silent lost updates.
- Works without holding long database locks.

## Health Checks

Separate liveness and readiness-style endpoints are provided. The main health endpoint checks database connectivity and reports draining state.

### Why

Load balancers need to distinguish a running process from a process that is ready to receive traffic.

## Security and Configuration

Secrets are loaded from AWS Secrets Manager when configured, with environment variables available for runtime overrides. Required production configuration is checked and warned about at startup.

### Benefits

- Secrets are not committed to source control.
- Deployment-specific configuration is externalized.
- Missing production configuration is visible early.

## Testing Strategy

The repository contains unit tests, live payment-flow tests, callback authentication tests, payment-rule tests, and ACME stub scenarios.

Important scenarios include:

- Duplicate payment requests.
- Timeout and unknown outcomes.
- Callback duplicates.
- Invalid callback authentication.
- State-transition rules.
- Reversal and partial refund behavior.
- Rate limiting and circuit breaking.

## Main Production Follow-ups

The technical-test implementation is intentionally focused, but production hardening could include:

- Persisting the selected payment channel if it is needed for reporting.
- Replacing channel strings with an enum or value object.
- Adding explicit conflict detection when the same `AppPaymentId` is reused with different payment details.
- Using a distributed rate limiter and circuit breaker across replicas.
- Applying migration execution through deployment pipelines rather than every application instance.
- Adding event retention and payload-redaction policies.
- Adding more load and concurrency testing.
- Adding outbox/event-publishing support if payment events must be delivered to other systems.

## Summary

The design prioritizes correctness and recoverability for a payment system. The most important decisions are stable transaction correlation, creation idempotency, append-only payment events, atomic callback processing, explicit state transitions, and reconciliation of uncertain gateway outcomes. These choices reduce duplicate payments, preserve audit history, and make failures recoverable rather than silently losing payment state.
