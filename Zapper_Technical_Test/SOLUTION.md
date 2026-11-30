# Solution

## 1. Architecture

The solution uses three layers in one web project:

- `Payments.Api`: FastEndpoints and HTTP endpoints.
- `Payments.Application`: services, DTOs, and callback authentication.
- `Payments.Infrastructure`: EF Core, PostgreSQL, repositories, and payment rules.

Use UUID v7 (`Medo.Uuid7`) for time-ordered IDs.

## 2. Payment flow

1. Validate the request.
2. Check `AppPaymentId` for idempotency. A unique index prevents duplicate payments.
3. Load the customer, sub-merchant, and stored card token.
4. Build the Acme request. `CardAcceptorName` uses the 40-character layout in Appendix A.
5. Save the payment as `Pending` before calling Acme. Generate `TransactionID` once and a unique 12-digit RRN.
6. Submit the request. `ResponseDetail.Code == "00"` means approved.
7. Set timeouts, transport errors, and 5xx responses to `Unknown`. Do not submit again with a new `TransactionID`.
8. Resolve uncertain payments with Payment Advice or RTTQ.

## 3. Notifications and payment state

- Process each callback in one database transaction.
- Store the notification, payment update, and payment event together.
- Use external event IDs and unique indexes to reject duplicates.
- Apply state changes through `PaymentRules`.
- Record late or invalid state changes as ignored events.
- Support partial refunds. Keep the original amount unchanged.
- Return 401 for invalid authentication and 404 for unknown payments.
- Use optimistic concurrency with `Version`.

## 4. Data model

Main tables:

- `Customers`, `StoredCards`, and `SubMerchants`
- `Payments`
- `PaymentEvents` (append-only history)
- `Notifications`
- `AcmeRequestLogs`

Store money as `long` minor units. Do not use floating-point values.

The daily report uses `PaymentEvents` and groups results by sub-merchant and currency. It uses UTC dates.

Use `EnsureCreated` for the assignment. Use EF Core migrations in production.

## 5. Acme client and stub

Use `IHttpClientFactory` and `SocketsHttpHandler` for pooled connections. Configure connection limits, timeouts, and bearer authentication.

The `AcmeStub` supports payment requests, RTTQ, Payment Advice, and signed Switch webhooks. Its test scenarios are documented in the README.

## 6. Resilience

- Limit Acme requests to 20 per second per process. For multiple service tasks, use a shared account-wide limiter or allocate per-task budgets that keep total traffic below Acme's limit.
- Retry 429 responses only when allowed. Honour `Retry-After` and reuse the same `TransactionID`.
- Use `StalePaymentReconciler` to resolve old `Pending`, `Processing`, and `Unknown` payments through RTTQ.
- Use a circuit breaker for repeated timeouts, transport errors, and 5xx responses.
- Do not count 4xx responses as circuit-breaker failures.
- Log request status and duration. Do not log secrets or payment request bodies.
- Convert incoming SAST timestamps to UTC before storage.

## 7. AWS deployment

- **Recommended deployment:** build the API image and store it in Amazon ECR; run it as an ECS Fargate service behind an Application Load Balancer (ALB). Keep tasks and Amazon RDS for PostgreSQL in private subnets, use Multi-AZ RDS for production availability, and expose only the ALB publicly. Route Acme's callback endpoints through the ALB with TLS and AWS WAF.
- **Configuration and secrets:** keep connection strings, Acme API credentials, and callback credentials in AWS Secrets Manager. Give the ECS task role least-privilege access to the relevant secret ARNs; use the task execution role for image pulls and log delivery. Do not put static AWS credentials in the container. `AwsSecretsManager__SecretId` loads the JSON configuration and the AWS SDK obtains credentials from the task role.
- **Database changes:** run EF Core migrations from CI/CD before deploying the new task revision. Keep `Database:MigrateOnStartup` and `Database:InitialiseOnStartup` disabled in production; demo seeding is for local development.
- **Scaling and health:** scale ECS tasks using CPU/memory and request volume, with bounds based on the RDS connection budget. The current Acme limiter is process-local; before scaling to multiple tasks, use a shared account-wide limiter or allocate a safe per-task budget under Acme's account-level rate limit. Configure ALB checks against `/health`; use `/health/live` for process liveness. Publish container logs and application metrics to CloudWatch, with alarms for task failures, elevated 5xx/latency, Acme timeouts and 429s, circuit-breaker openings, stale-payment reconciliation, and database health. Add distributed tracing (for example, OpenTelemetry exported to AWS X-Ray) when operating beyond the assignment.
- **Shutdown:** configure the ECS stop timeout to exceed the app's drain window. On `SIGTERM`, the service marks itself as draining, rejects new non-health requests, and allows in-flight requests to finish. Payments persisted as pending or unknown can be reconciled with Acme RTTQ after restart.

**Other AWS options:** ECS on EC2 uses the same service model with customer-managed compute and can improve utilization or provide instance-level control. EC2 running Docker or the included systemd unit is a simpler alternative for a small deployment, but requires you to manage patching, capacity, and high availability. EKS is appropriate when the organization already standardizes on Kubernetes, but adds cluster and workload operations that are not needed for this service. In each option, retain private RDS access, workload IAM roles, managed secrets, deployment-time migrations, and a public TLS-protected callback ingress.

## 8. AI workflow and validation

AI tools helped with scaffolding, the stub, tests, Docker files, and documentation. I reviewed the generated code against Appendix A.

Tests cover:

- Payment state rules and duplicate requests.
- Callback authentication and HMAC.
- Card acceptor name layout and timestamps.
- Rate limiting and circuit-breaker behaviour.
- PostgreSQL integration and payment reconciliation.
- Docker Compose end-to-end scenarios.

## 9. Production follow-up

- Apply EF migrations through CI/CD.
- Keep audit logs and application diagnostics.
- Consider monthly table partitioning and archived payloads as volume grows.
- Add settlement reconciliation and a summary table when required.




## 10. Run tests

1. Open the `Zapper_Technical_Test` solution root folder.
2. Open PowerShell in this folder.
3. Run the test script:

```powershell
C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe -ExecutionPolicy Bypass -File .\run-tests.ps1 -OpenReport
```

The unit tests and live tests start the `AcmeStub` project automatically and use it for payment requests and gateway responses. The script also starts Docker containers for the test environment, including a real PostgreSQL database with seed data. The live tests use `Testcontainers.PostgreSql`. Test containers are removed after the run.

The script passes `-verbose` to xUnit v3. The HTML report lists each test and its duration. Find the report in `TestResults/test-report.html`. The test output is also saved in the `TestResults` folder.

Review the console output. It shows payment events, such as `Insert payment`, `Approved`, and `Reversed`.

## 11. Inspect PostgreSQL

The live tests use a temporary PostgreSQL container. To inspect a persistent database, start the Docker Compose stack:

```cmd
docker compose up -d
```

Connect with pgAdmin or Adminer:

- **Host:** `localhost`
- **Port:** `5432`
- **Database:** `zapper_payments`
- **Username:** `postgres`
- **Password:** `postgres`

Use the values in `docker-compose.yml` if they differ.

To start Adminer:

```cmd
docker run --rm -p 8081:8080 --network host adminer
```

Open `http://localhost:8081`. Select **PostgreSQL** and connect to `localhost:5432`.
