# Veridian Payments Integration Service: Design Rationale

Veridian Pay is fictional. This self-directed portfolio proof of concept
(POC) develops a payment-integration brief into a testable product-style
scenario. This document records the main decisions, their reasons, benefits,
and remaining risks.

## 1. Purpose and scope

The service:

- Receives payment requests from a merchant application.
- Loads customer, stored-card-token, and sub-merchant data.
- Builds and submits payment requests to the fictional Acme Pay provider.
- Stores payment records and payment lifecycle events.
- Receives Acme notifications.
- Supports payment status queries.
- Produces daily merchant settlement summaries.
- Uses a SQL database for durable payment data.
- Handles duplicate requests and duplicate or out-of-order notifications.
- Supports approvals, declines, reversals, refunds, and uncertain outcomes.
- Runs in containers and fits an Amazon Web Services (AWS) deployment model.
- Includes diagnostics and automated tests.

It also uses the AWS Secrets Manager .NET SDK to load deployment secrets.

## 2. Technology and structure

### 2.1 C# and .NET 8

The project targets `net8.0`. .NET 8 is a Long-Term Support (LTS) release with
support scheduled to end in November 2026. A production deployment should
plan an upgrade to a current LTS release, with package compatibility checks
and regression tests.

### 2.2 FastEndpoints

FastEndpoints is an endpoint-focused alternative to controllers and to .NET
Minimal APIs. Each endpoint is one use case. It defines the route and request
contract, then delegates business validation and workflow to an application
service.

Benefits:

- Clear responsibility per endpoint.
- Less boilerplate than controllers.
- Clean separation of HTTP handling from business rules.
- Services can be tested without starting a web server.
- Standard ASP.NET Core dependency injection.

The trade-off is a dedicated endpoint type for each operation. For this
focused API, that keeps each route and its HTTP behaviour easy to find without
putting payment rules in the endpoint.

### 2.3 Application services, EF Core, and Unit of Work

Application services coordinate use cases. Entity Framework Core (EF Core)
gives typed data access, change tracking, and transactions. Repositories and a
Unit of Work group related changes into one commit or rollback. This keeps
payment rules apart from HTTP and SQL concerns and supports focused tests.

### 2.4 UUID version 7 with Medo.UUID

Internal identifiers use UUIDv7. These IDs are roughly time-ordered, which can
improve index locality compared with random UUIDv4 values. Each instance can
generate IDs without a central sequence service. .NET 11 has native UUIDv7;
earlier versions need the `Medo.UUID` package.

UUIDv7 does not give business idempotency or guarantee event order. The
database stays the authority for uniqueness. Business keys such as
`AppPaymentId` and provider event identifiers have unique constraints.

### 2.5 Payment processing sequence

1. Validate the request, amount, and identifiers.
2. Check whether the `AppPaymentId` already exists.
3. If it exists, return the stored payment. Do not charge again.
4. Load the customer, stored card token, and sub-merchant details.
5. Create and persist the local payment with a stable `TransactionId`.
6. Build the provider request from persisted data.
7. Submit to Acme using the same `TransactionId`.
8. Store the provider response and update the payment state.
9. If the outcome is uncertain, keep an `Unknown` or `Processing` state.
10. Resolve it using provider advice or the transaction query (RTTQ).

Why persist before the provider call? The database holds the payment identity
and correlation key before the external side effect. If the process stops
early, the payment can still be recovered and reconciled.

### 2.6 The payment events entity

This table records each lifecycle event and its transaction identifiers. It:

- Links the Veridian and Acme transaction IDs.
- Detects duplicate requests and notifications.
- Tracks approvals, declines, reversals, refunds, and their order.
- Supports audit and reconciliation.

Principle: process each unique payment event once, and keep its history.

### 2.7 Why Switch callbacks are separate

Payment Advice communicates the result of the original authorisation request.
Switch events communicate later financial adjustments, such as reversals and
refunds. They have a separate payload, signature, event identifier, and
correlation path. A signed Switch event is matched to the original payment by
retrieval reference number, then validated for approval, currency, event type,
and legal state transition. Keeping the event sources distinct preserves
meaning and audit history. It also handles the risk that a reversal or refund
arrives more than once or before an earlier notification.

## 3. Idempotency and concurrency

Idempotency means that repeating the same logical request does not create a
second payment.

- `AppPaymentId` is the client-supplied idempotency key. The service returns
  the stored result for an existing key.
- An application check alone is not enough. Two concurrent requests can both
  pass it. A database unique index gives the final protection.
- On a unique-constraint conflict, the service loads and returns the existing
  payment.
- Provider notification identifiers, such as the Switch transaction UUID, also
  have unique constraints.
- A notification is recorded and applied in one database transaction.

## 4. Payment lifecycle and event ordering

Explicit transition rules control payment state. A provider notification is
evidence. It must not overwrite state without validation. The service:

- Processes each event once.
- Checks out-of-order events against permitted transitions.
- Stops a late approval from undoing a recorded reversal or refund.
- Supports partial refunds.
- Keeps the original amount and records the refunded amount separately.
- Stores timestamps and provider identifiers for audit.

## 5. Circuit breaker and outbound protection

The Acme circuit breaker protects the service when the provider is slow or
down. After a set number of transient failures, the circuit opens for a set
period. Requests then fail fast. A later probe checks for recovery.

Failure signals are timeouts, connection failures, and provider server errors.
Business declines and client validation errors are not availability failures.
An open circuit is an availability problem, not a decline.

The circuit breaker is process-local. That is fine for one instance. With
several instances, each has its own state.

### 5.1 Rate limiting and HTTP 429

The outbound HTTP client uses a token bucket configured by default for 18
requests per second, below the provider's stated 20 requests per second
account limit. It also uses a bounded queue. After HTTP 429, it follows
provider guidance such as the `Retry-After` header and applies a bounded retry
policy to avoid retry storms. This reduces HTTP 429 responses and protects
both sides. The current limiter is process-local; a shared limit is needed if
the provider applies one quota to the whole merchant account.

A 429 response means that attempt was rejected for capacity, while a timeout
does not prove the payment failed. The service keeps the original
`TransactionId` for bounded 429 retries and reconciliation. Before production,
verify the provider's idempotency contract; a stable ID alone does not make
every retry safe. The service never resolves an uncertain payment by
submitting a new payment with a different ID.

## 6. Timeouts and reconciliation

A timeout means no response arrived in time. Acme may still have processed the
payment. The service therefore:

- Keeps the payment in an uncertain state.
- Uses the original `TransactionId` for RTTQ or reconciliation.
- Processes later Payment Advice or Switch notifications idempotently.
- Runs a bounded background job for stale payments.
- Never moves an uncertain payment to `Declined` without provider evidence or a
  defined policy.

This lowers the risk of a second charge after a lost response.

## 7. Persistence, audit, and reporting

The SQL model stores payments, lifecycle events, provider notifications, and
provider interaction diagnostics. EF Core migrations make schema changes
repeatable.

- Payment records are the current queryable state.
- Payment events keep lifecycle history.
- Notification records support duplicate detection and callback investigation.
- Acme request logs support troubleshooting. Sensitive values are redacted.
  Card tokens, credentials, and secrets never appear in ordinary logs.

Daily summaries group by business date, sub-merchant, and currency. They report
approved, declined, reversed, and refunded counts and values.

## 8. Testing strategy

Tests focus on payment risks and business rules, including failure paths.

- **Domain unit tests:** valid and invalid transitions, late and duplicate
  approvals, reversals, partial refunds.
- **Idempotency tests:** repeated `AppPaymentId` returns the same payment.
  Concurrent duplicates make one payment and one provider submission.
- **Security tests:** callback Basic authentication and HMAC signature checks
  against the exact request body.
- **Provider integration tests:** approved, declined, timeout, duplicate
  notification, and reconciliation scenarios using the Acme stub.
- **Circuit breaker tests:** closed, open, probe, and recovery.
- **Database integration tests:** persistence, unique constraints,
  transactions, and reporting against PostgreSQL.
- **Configuration tests:** AWS Secrets Manager JSON parsing, key flattening,
  precedence, mappings, and reload.

Database tests run against a real PostgreSQL container, with EF Core
migrations applied before the tests.

## 9. AWS deployment and secret management

The application is containerised for a consistent runtime. The hosting choice
depends on scale, availability, ownership, and cost. These are design options.
I did not deploy this project to every service listed.

- **Amazon ECR:** private, versioned image registry.
- **Amazon EC2:** direct control of the host. Good for a small, simple setup.
- **Amazon ECS with AWS Fargate:** managed container orchestration without
  host management. A possible production setup is Fargate for the API, ECR for
  the image, an Application Load Balancer for HTTPS, RDS for PostgreSQL,
  Secrets Manager for credentials, and IAM task roles.
- **AWS Elastic Beanstalk:** managed application platform with less
  infrastructure configuration. It usually runs on EC2 behind the scenes.
- **Network and HTTPS:** public traffic enters through a load balancer. The
  container and database are not exposed to the internet. Security groups allow
  only required traffic. Database connections use TLS.
- **IAM:** attach a role to the instance, task, or environment. Grant access
  only to the needed secret and key. Do not store long-lived access keys.
- **Secrets Manager:** holds the database connection string, Acme API key,
  callback Basic auth credentials, and HMAC secret. These never go in source
  code, images, or committed configuration. JSON keys map to .NET configuration
  keys such as `ConnectionStringsDefault` and `AcmeApiKey`.
- **Amazon RDS for PostgreSQL:** managed, private database. Run migrations as a
  controlled deployment step. Never use demo seeding or automatic schema
  creation in production.
- **Secret refresh and rotation:** loaded secrets do not refresh on their own.
  Define a reload or restart policy. Verify new credentials before retiring old
  ones.

## 10. Graceful and hard shutdown

On graceful shutdown, ASP.NET Core stops accepting requests and drains
in-flight work within the shutdown timeout. Hosted services receive
cancellation, and `CancellationToken` values flow through database and HTTP
calls. The container stop timeout must be longer than the drain timeout.

The payment is saved before the Acme call. If the process dies, the record
remains. A later reconciliation job resolves `Pending` or `Unknown` payments
using the correlation identifier. Cancelling an HTTP request does not prove
the provider cancelled the transaction.

## 11. Decisions and benefits

| Decision | Reason | Benefit |
| --- | --- | --- |
| FastEndpoints | Keep endpoints focused | Clear contracts, testable services |
| Application services | Separate workflow from HTTP and persistence | Reusable business logic |
| EF Core and SQL | Durable payment data | Transactions, constraints, reporting |
| UUIDv7 (Medo.UUID) | Time-ordered IDs | Better index locality, no ID service |
| Persist before provider call | Store correlation data first | Recovery and reconciliation |
| Unique idempotency keys | Retries and concurrency | No duplicate logical payments |
| Explicit state transitions | Events repeat or arrive out of order | Consistent history |
| Circuit breaker | Acme can fail or slow down | Fail fast, protect resources |
| Rate limiter | Provider capacity is finite | Fewer HTTP 429 responses |
| Separate Payment Advice and Switch flows | Authorisation outcomes differ from later reversals and refunds | Correct event meaning and auditable corrections |
| Secrets Manager and IAM roles | Credentials are secrets | No embedded keys, least privilege |
| Failure-focused tests | Risk lives in edge cases | Regression protection |
| Container deployment | Consistent runtime | Repeatable builds |
| Managed hosting option | Less infrastructure upkeep | Lower host-management load |

## 12. Assumptions and boundaries

- Caller authentication is out of scope. Acme callback authentication is in scope.
- Acme Pay is fictional. The stub models its documented behaviour and failures.
- The project targets .NET 8. A production upgrade needs dependency and
  regression checks.
- The circuit breaker and rate limiter are process-local. They do not enforce a
  shared quota across instances.
- UUIDv7 gives time-ordered IDs. It does not give idempotency or event order.
- The AWS options describe an approach. They do not mean every service was
  deployed.
- Production needs more security, availability, observability, capacity, and
  operational controls.

## 13. Conclusion

The design puts payment correctness ahead of a simple synchronous flow.
Durable payment identity, database constraints, explicit lifecycle rules,
provider reconciliation, and focused tests address the main risks of a payment
integration. Containers give consistent execution. IAM and Secrets Manager keep
credentials out of images and source code.

This project shows the core design and test approach. It is not a complete
production system.
