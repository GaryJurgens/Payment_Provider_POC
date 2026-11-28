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

- Limit Acme requests to 20 per second across all service instances.
- Retry 429 responses only when allowed. Honour `Retry-After` and reuse the same `TransactionID`.
- Use `StalePaymentReconciler` to resolve old `Pending`, `Processing`, and `Unknown` payments through RTTQ.
- Use a circuit breaker for repeated timeouts, transport errors, and 5xx responses.
- Do not count 4xx responses as circuit-breaker failures.
- Log request status and duration. Do not log secrets or payment request bodies.
- Convert incoming SAST timestamps to UTC before storage.

## 7. AWS deployment

- Store the container image in ECR.
- Run the service on ECS Fargate behind an Application Load Balancer.
- Use private subnets and RDS PostgreSQL Multi-AZ.
- Expose callback routes through the ALB and WAF.
- Store secrets in AWS Secrets Manager or Systems Manager Parameter Store.
- Scale ECS tasks using CPU and request count.
- Use CloudWatch logs and metrics. Add health checks, traces, and alarms.
- Configure graceful shutdown so ECS can drain requests.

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
