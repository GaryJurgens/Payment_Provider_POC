# Solution

This is a self-directed portfolio proof of concept (POC), developed from a
technical payment-integration brief. I use it to demonstrate how I turn
requirements into an architecture, validate payment flows, handle failure, and
test the important edge cases.

It models a payment integration for **Veridian Pay**, a fictional company,
using the fictional **Acme Pay** provider. A merchant application creates
payment orders; the service submits them, tracks their lifecycle, and resolves
uncertain outcomes. The provider is a local stub, not a live payment network.
All company names, IDs, and data are fictional.

The core engineering challenge is preserving correct payment state when
requests are retried, callbacks are duplicated or out of order, and provider
responses time out. The implementation and tests focus on idempotency, payment
state transitions, reconciliation, callback validation, and resilience.

The solution focuses on the risks that matter most in a payment system:

- Avoiding duplicate charges.
- Keeping payment state correct when messages arrive late or more than once.
- Keeping an audit trail.
- Handling slow or unavailable provider services.
- Recovering payments when the provider result is uncertain.

The design is intentionally practical. It uses a small service, a relational
database, and a test stub. It does not add infrastructure that the project
does not need.

The repository also contains two longer documents:

- [`Design_Rationale.md`](../docs/Design_Rationale.md) explains the
  design choices and trade-offs.
- [`AI_Code_Use_Rationale.md`](../docs/AI_Code_Use_Rationale.md) explains the
  AI-assisted development approach.

The original project brief and Acme API specification define the scenario and
provider contract. The implementation is a portfolio exercise, not a claim
that Veridian Pay or Acme Pay is a real product.

## 1. Requirements and implementation

The implementation meets the main project requirements:

- C# and .NET 8.
- PostgreSQL with Entity Framework Core.
- A containerised API.
- A containerised Acme Pay stub.
- Environment-based configuration.
- Payment creation and status queries.
- Payment Advice and Switch callbacks.
- Duplicate and out-of-order notification handling.
- Reversals and refunds.
- Timeout handling and Real Time Transaction Query (RTTQ) reconciliation.
- A daily payment summary.
- Unit tests and live tests.
- An AWS deployment design.

The service also includes features beyond the minimum requirements:

- UUID version 7 identifiers.
- Database-backed Acme request logs.
- A database-backed application log queue.
- A circuit breaker.
- A rate limiter with bounded HTTP 429 retries.
- Health and liveness endpoints.
- Graceful shutdown with in-flight request tracking.
- AWS Secrets Manager configuration support.
- An automated stale-payment reconciliation service.

## 2. Architecture

The solution uses three layers in one web project:

- `Payments.Api` contains the HTTP endpoints and request pipeline.
- `Payments.Application` contains payment services, data transfer objects
  (DTOs), callback authentication, and application rules.
- `Payments.Infrastructure` contains Entity Framework Core, PostgreSQL,
  repositories, configuration, logging, and hosting services.

FastEndpoints keeps each HTTP operation in a focused endpoint. The endpoint
maps an HTTP request to an application service and maps its result to an HTTP
response. This keeps payment rules out of the transport layer and makes route
contracts easy to locate. The trade-off is one endpoint class per use case;
that explicit structure is useful for this small API and avoids growing a
large controller with mixed responsibilities.

### Main endpoints

| Endpoint | Purpose |
|---|---|
| `POST /api/payments` | Create or retrieve a payment |
| `GET /api/payments/{PaymentId}` | Get a payment by internal ID |
| `GET /api/payments/by-app-payment-id/{AppPaymentId}` | Get a payment by the app's ID |
| `POST /api/callbacks/payment-advice` | Receive Acme Payment Advice |
| `POST /api/callbacks/switch` | Receive an Acme Switch webhook |
| `GET /api/reports/daily-summary` | Get a daily payment summary |
| `GET /health/live` | Check whether the process is alive |
| `GET /health` | Check whether the service and database are ready |

Payment Advice uses Basic authentication. The Switch webhook uses an HMAC
signature. HMAC means hash-based message authentication code.

## 3. UUID version 7

The service uses UUID version 7, generated with the `Medo.Uuid7` package.

UUID means universally unique identifier. UUID version 7 includes a time
component and random bits. This gives the identifiers an approximate time order.
The order can improve database index locality compared with fully random UUID
version 4 values.

UUID version 7 also works well when several service instances create IDs at the
same time. No central number service is needed. Its time component gives an
approximate ordering, not a strict ordering across machines or events.

UUID version 7 does not provide business idempotency. It does not decide which
payment event is correct. The database handles those rules with:

- A unique `AppPaymentId`.
- A unique Acme transaction ID.
- A unique retrieval reference number.
- Unique external notification IDs.
- Explicit payment state rules.

This separation is important. An identifier can be unique without being a
business rule.

## 4. Assumptions

The scope excludes caller authentication, paging, and batch operations.
The service does not implement them.

The following data is seeded for local testing:

- Customers.
- Stored card tokens.
- Sub-merchants.

The service does not manage the lifecycle of that seed data.

Other assumptions are:

- A timeout or network failure does not prove that Acme rejected the payment.
  The service marks the payment as `Unknown`.
- The service does not submit an uncertain payment again with a new transaction
  ID. That could create a second charge.
- Acme response code `00` means approved. Other provider response codes are
  treated as declines when the provider has returned a definite result.
- Amounts use the smallest unit of the currency. The default currency is ZAR,
  the South African rand.
- Acme timestamps use South African Standard Time (SAST). The service converts
  them to Coordinated Universal Time (UTC) before storing them.
- Daily summaries use UTC dates.
- The rate limiter and circuit breaker are process-local. A multi-instance
  deployment needs an account-wide rate limit.

## 5. Payment processing

The service follows this sequence when the app submits a payment:

1. Validate the request.
2. Check the app's `AppPaymentId`.
3. Return the existing payment when the ID was already used.
4. Load the customer, stored card, and sub-merchant.
5. Build the Acme request from stored data.
6. Create the internal payment, transaction ID, and retrieval reference number.
7. Save the payment as `Pending`.
8. Submit the request to Acme.
9. Store the provider response and update the payment state.
10. Reconcile an uncertain payment with Payment Advice or RTTQ.

The service saves the payment before it calls Acme. This is one of the most
important choices in the design. If the process stops after the provider call,
the database still contains the payment identity and the provider correlation
ID. A later callback or RTTQ request can resolve the payment.

The app's payment ID provides idempotency. The application checks it first, but
the database unique index provides the final protection. This matters when two
requests arrive at the same time.

If both requests pass the application check, only one can insert the unique
value. The other request loads the existing payment and returns it. This
protects the customer from duplicate charges.

## 6. Payment states and notifications

Acme can deliver the same notification more than once. It can also deliver
notifications out of order.

The service processes each callback in one database transaction:

1. Authenticate the callback.
2. Save the notification.
3. Detect a duplicate external event.
4. Apply the state transition.
5. Save a payment event.
6. Commit the transaction.

The notification, payment update, and payment event therefore remain
consistent.

`PaymentRules` controls state changes. A notification is evidence about a
payment. It is not allowed to overwrite a later, stronger state.

The rules protect these cases:

- A duplicate approval does not create another event.
- A late approval cannot undo a reversal.
- A late approval cannot undo a refund.
- A declined payment cannot later become approved.
- A reversal cannot be applied twice.
- A refund can be partial.
- A refund keeps the original payment amount unchanged.
- An event that cannot change state is recorded as ignored.

The `Version` field provides optimistic concurrency. It helps protect one
payment when several notifications arrive together.

Invalid callback credentials return HTTP 401. A callback for an unknown payment
returns HTTP 404.

### Why Payment Advice and Switch are separate

Payment Advice reports the outcome of the original payment request. Switch
reports later financial events, such as a reversal or refund. Those events have
their own transaction UUID and are correlated to the original payment by its
retrieval reference number. Keeping the two callback contracts separate
preserves their different meanings and validation rules.

The Switch path verifies an HMAC signature over the exact raw request body,
then checks approval, currency, event type, and whether the current payment
state permits the reversal or refund. A unique external event ID and a
database transaction prevent duplicate delivery from applying the same change
twice. This matters because a callback can arrive more than once or out of
order. A reversal may also arrive while the original payment is still in
flight, so the state rules explicitly allow that provider-reported correction.

## 7. Data model and reporting

The main database tables are:

- `Customers`.
- `StoredCards`.
- `SubMerchants`.
- `Payments`, which stores the current payment state.
- `PaymentEvents`, which stores the payment history.
- `Notifications`, which stores provider notifications.
- `AcmeRequestLogs`, which stores provider request diagnostics.
- `ApplicationLogs`, which stores structured application logs.

The service stores money as a `long` in minor units. It does not use floating
point values for money.

### Why current state and event history are separate

The `Payments` table makes current status queries fast. The append-only
`PaymentEvents` table preserves the full payment history.

This design supports:

- Customer and merchant status queries.
- Payment audit and investigation.
- Duplicate detection.
- Reconciliation.
- Settlement reporting.

The cost is that current state and history must change together. The
notification service does this in one transaction.

### Daily summary

The daily summary endpoint groups payment events by:

- Date.
- Sub-merchant.
- Currency.

It reports the count and total value of:

- Approved payments.
- Declined payments.
- Reversals.
- Refunds.

The report uses payment events instead of only the current payment row. This
keeps the settlement history visible after a payment changes state.

### Future database changes

If transaction volume grows, I would:

1. Partition payment events, notifications, and provider logs by month.
2. Archive old provider payloads.
3. Add a pre-built daily summary table or materialised view.
4. Move reporting to a read replica.
5. Add settlement reconciliation against bank files.
6. Tune indexes from real query data.

## 8. Acme client and stub

The Acme client uses `IHttpClientFactory` and `SocketsHttpHandler`. This
provides connection pooling and reuse.

The client:

- Sends bearer authentication.
- Uses the PascalCase fields required by Acme.
- Applies a configured timeout.
- Accepts additional provider response fields.
- Records request and response diagnostics.
- Keeps the same transaction ID when it retries a safe request.

The Acme stub supports:

- Payment requests.
- Transaction queries.
- Payment Advice.
- Signed Switch webhooks.
- Reversal control requests.
- Refund control requests.
- Repeated advice control requests.

The payment amount selects test scenarios:

| Amount | Scenario |
|---|---|
| `5100` | Declined with code `51` |
| `505` | Declined with code `05` |
| `22222` | Approved with duplicate advice |
| `33333` | Approved with delayed advice |
| `77777` | Processing response followed by advice |
| `99999` | Delayed provider response and later advice |
| Any other amount | Approved with advice |

These scenarios make the failure cases repeatable. They allow the tests to
exercise the payment service instead of relying on a real provider.

## 9. Resilience and operability

The scenario says that Acme can be slow and that the service must support
concurrent use. The implementation uses several controls.

### Rate limiting

The Acme client uses a token-bucket rate limiter. The configured default is 18
requests per second per process, below the provider's stated 20 requests per
second account limit. Requests wait in a bounded queue instead of creating
unlimited work.

The handler handles HTTP 429 responses. HTTP 429 means too many requests. The
handler:

1. Reads the `Retry-After` header.
2. Waits for the configured period.
3. Retries within a fixed limit.
4. Reuses the same transaction ID.

The handler uses at most three retries by default and caps a single
`Retry-After` wait at five seconds. A 429 response indicates that the provider
rejected that request for capacity reasons; the retry remains bounded and uses
the same transaction identity. Before production, the provider's idempotency
contract must be verified rather than inferred from the identifier alone.
The current limiter is process-local. A production deployment with several
tasks must use a shared account-wide limit or assign each task a safe share of
the total limit.

### Circuit breaker

The circuit breaker records:

- Timeouts.
- Transport failures.
- HTTP 5xx responses.

It does not count normal business declines or other HTTP 4xx responses as
provider health failures.

After repeated provider failures, the circuit opens. New calls fail fast for a
short period. A later probe checks whether Acme has recovered. This stops an
unhealthy provider from consuming all application resources.

### Reconciliation

`StalePaymentReconciler` finds old `Pending`, `Processing`, and `Unknown`
payments. It uses the original transaction ID to query Acme through RTTQ.

This is safer than submitting a new payment. A timeout does not prove that the
provider did not process the original request.

### Logging and health

The service records:

- HTTP request method, path, status, and duration.
- Acme request status and duration.
- Payment events.
- Notification records.
- Provider request diagnostics.
- Application logs in batches.

Secrets and payment request bodies are not written to normal logs.

The service provides:

- `/health/live` for process liveness.
- `/health` for database readiness.
- A draining response during shutdown.

The current implementation uses structured logs and health endpoints. Metrics
and distributed tracing would be the next observability improvement for a
larger deployment.

## 10. Graceful shutdown

Payment calls can be in flight when a container or service manager stops the
application.

The shutdown design:

1. Receives `SIGTERM`.
2. Marks the service as draining.
3. Rejects new non-health requests.
4. Tracks active requests.
5. Gives active work time to finish.
6. Logs work that remains when the shutdown limit expires.

The Docker Compose service uses a stop grace period that is longer than the
application drain period. The EC2 systemd unit also sets a stop timeout.

Persisting the payment before calling Acme provides recovery if a hard stop
still interrupts an outbound request. RTTQ can resolve the payment after
restart.

## 11. AWS deployment design

This project does not need a live AWS deployment. The repository includes
a containerised design that can run on AWS.

### Recommended deployment

1. Build the API container.
2. Push the image to Amazon Elastic Container Registry (ECR).
3. Run the image as an Amazon Elastic Container Service (ECS) service on
   AWS Fargate.
4. Put an Application Load Balancer (ALB) in front of the service.
5. Store PostgreSQL in Amazon Relational Database Service (RDS).
6. Keep the tasks and database in private subnets.
7. Expose only the ALB to the public internet.

Fargate is a good fit because it runs containers without requiring the team to
manage virtual machines. ECS can replace failed tasks and scale the service.

Use Multi-AZ RDS for production availability. Use TLS for database connections
and public callback traffic. AWS WAF can protect the public ALB.

### Configuration and secrets

AWS Secrets Manager should hold:

- The database connection string.
- The Acme API key.
- Callback credentials.
- The callback signing secret.

The ECS task role should read only the required secret. The task execution role
should pull the image and publish logs. The container should not contain long
term AWS access keys.

The application supports `AwsSecretsManager__SecretId`. The AWS SDK obtains
credentials from the task or EC2 role.

The service also includes an EC2 systemd deployment option. It is useful for a
small installation, but the operator must manage patching, capacity,
availability, and deployment.

### Database deployment

Run EF Core migrations as a controlled deployment step in CI/CD (continuous
integration and continuous delivery). Do not use demo seed data in production.
Keep automatic startup migration and initialisation disabled in production.

### Scaling

Scale ECS tasks using:

- CPU.
- Memory.
- Request volume.
- Payment latency.
- Acme failure rate.

Set limits from the RDS connection budget and Acme account rate limit. Before
running several tasks, replace the process-local Acme limit with a shared
account-wide control or allocate a safe per-task limit.

### Signals and alerts

Send application and container logs to CloudWatch. Alert on:

- Task failures.
- High HTTP 5xx rates.
- High request latency.
- Acme timeouts.
- Acme HTTP 429 responses.
- Circuit breaker openings.
- Stale payments.
- Database health failures.

Add OpenTelemetry traces and AWS X-Ray when the service needs distributed
tracing across several components.

## 12. AI-assisted development

I set myself a rule for this project: use AI-assisted development, but keep
engineering judgment in charge.
I used AI as an assistant, not as a replacement for design or review.

The full explanation is in
[`AI_Code_Use_Rationale.md`](../docs/AI_Code_Use_Rationale.md).

### Why I used Zoo Code

I chose Zoo Code in Visual Studio Code with OpenRouter instead of depending on
one model-specific coding tool.

This gave me a flexible development workflow:

- I could select a suitable model for each task.
- I could use a stronger model for architecture and review.
- I could use a lower-cost model for focused implementation work.
- I avoided locking the project to one vendor's tool.

This was a deliberate engineering choice. The tool was less important than the
review process and the responsibility for the final result.

### Why I used several models

- Claude Sonnet supported architecture analysis and technical review.
- Gemini supported focused implementation work.
- ChatGPT supported requirements extraction and business summaries.

I gave each task the project brief, the Acme API specification, the current project
structure, and the relevant code patterns. I broke the work into separate
components so that each change could be reviewed before integration.

### Why I used Visual Studio 2026

I used Visual Studio 2026 as the main engineering environment for:

- Building the complete solution.
- Finding compiler and integration errors.
- Debugging the API and the stub.
- Reviewing project references and configuration.
- Running tests.
- Integrating and correcting AI-generated changes.

Zoo Code was useful for assisted task work. Visual Studio provided the full
solution view and the final engineering control. Using both tools kept the
workflow productive without reducing the quality checks.

### Work delegated to AI

AI helped with:

- Initial scaffolding.
- The Acme stub.
- Dockerfiles.
- Test setup and test drafts.
- First drafts of documentation.

I treat the stub as supporting infrastructure. This allowed
me to use AI for much of the stub work and focus my engineering time on the
payment service and integration.

### Decisions kept under engineering control

I made and reviewed the important design decisions:

- Persist the payment before the provider call.
- Use the app payment ID as an idempotency key.
- Use database constraints for concurrency protection.
- Keep uncertain payments unresolved until reconciliation.
- Use explicit payment state rules.
- Protect the provider with a rate limiter and circuit breaker.
- Use the original transaction ID during reconciliation.
- Store provider diagnostics without exposing secrets.
- Use AWS Secrets Manager and workload roles for production secrets.
- Use graceful shutdown and durable payment state.

### Examples of correction and review

The review process found and corrected several issues:

- The `CardAcceptorName` layout used a guessed card message layout. I changed
  it to match the fixed 40-character layout in the Acme API specification.
- The RTTQ response model was incomplete and reconciliation was not being used.
  I added the response fields and reconciliation flow.
- The Acme response model did not include `AuthCode`, `ReconID`, and
  `AuthAmount`. I added and persisted them.
- I reviewed duplicate notifications, timeouts, reversals, refunds, and late
  approvals against the payment state rules.

## 13. Validation

I validated the implementation against the original project brief and the
Acme API specification. The goal of this portfolio exercise is to show the
review and problem-solving process, not to present AI output as production
evidence.

The tests cover:

- Payment approval.
- Payment decline.
- Duplicate app payment IDs.
- Duplicate notifications.
- Callback Basic authentication.
- Switch HMAC validation.
- Reversals.
- Refunds.
- Payment state rules.
- SAST to UTC time conversion.
- Rate limiting.
- Circuit breaker state changes.
- PostgreSQL persistence.
- Daily summary access.
- Timeout and RTTQ reconciliation.
- Health endpoints.
- Synthetic payment scenarios.

The live tests use Testcontainers PostgreSQL and the Acme stub. They exercise
the API and then inspect the database. This checks both the HTTP result and the
stored payment history.

The recorded validation includes a Release build with no warnings or errors
and 59 passing tests.

The last review also checked:

- The database unique indexes.
- Transaction boundaries.
- Redaction of sensitive provider data.
- Environment-based configuration.
- Docker Compose startup.
- Shutdown timeouts.
- The production configuration path through AWS Secrets Manager.

## 14. Production follow-up

Before a production launch, I would:

- Add Prometheus or OpenTelemetry metrics.
- Add Grafana or CloudWatch dashboards.
- Use a shared Acme rate limit across service instances.
- Add settlement reconciliation against bank files.
- Add database backup and restore tests.
- Add capacity tests for the expected payment volume.
- Review callback network controls and public ingress rules.
- Upgrade the .NET runtime when the supported production baseline changes.

These are production improvements. They are not required to demonstrate the
core design.

## 15. Run tests

1. Open the `Veridian_Payments` folder.
2. Open PowerShell in that folder.
3. Run the test script:

```powershell
C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe -ExecutionPolicy Bypass -File .\run-tests.ps1 -OpenReport
```

The script runs the unit and live tests. The live tests start the Acme stub and
use Testcontainers PostgreSQL. The test containers are removed after the run.

The script passes `-verbose` to xUnit v3. It saves the HTML report at:

```text
TestResults/test-report.html
```

The test output is also saved in the `TestResults` folder.

## 16. Inspect PostgreSQL

To start a persistent local database:

```cmd
docker compose up -d
```

Connect with pgAdmin or Adminer:

- **Host:** `localhost`
- **Port:** `5432`
- **Database:** `veridian_payments`
- **Username:** `postgres`
- **Password:** `postgres`

Use the values in `docker-compose.yml` if they differ.

To start Adminer:

```cmd
docker run --rm -p 8081:8080 --network host adminer
```

Open `http://localhost:8081`. Select PostgreSQL and connect to
`localhost:5432`.
