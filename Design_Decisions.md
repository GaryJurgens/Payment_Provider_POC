# Design Decisions and Implementation Notes

This document describes the implementation currently present in this repository. It distinguishes code-backed behavior from design intent in the existing documentation, and calls out requested features that are not implemented. A statement in `README.md` or `SOLUTION.md` is not treated as proof when the source differs.

## Table of contents

- [Evidence and scope](#evidence-and-scope)
- [Architecture and dependency flow](#architecture-and-dependency-flow)
- [.NET target and support lifecycle](#net-target-and-support-lifecycle)
- [EF Core and PostgreSQL persistence](#ef-core-and-postgresql-persistence)
- [FastEndpoints and HTTP API](#fastendpoints-and-http-api)
- [Middleware, security, and observability](#middleware-security-and-observability)
- [Services, interfaces, and dependency injection](#services-interfaces-and-dependency-injection)
- [Repository pattern and unit of work](#repository-pattern-and-unit-of-work)
- [UUIDv7, application keys, and RRN](#uuidv7-application-keys-and-rrn)
- [Medo.Uuid7 dependency](#medouuid7-dependency)
- [Idempotency and duplicate handling](#idempotency-and-duplicate-handling)
- [RRN terminology and use](#rrn-terminology-and-use)
- [Payment lifecycle and end-to-end flow](#payment-lifecycle-and-end-to-end-flow)
- [Payment events and notifications](#payment-events-and-notifications)
- [Accounting scope: double-entry is not implemented](#accounting-scope-double-entry-is-not-implemented)
- [Acme circuit breaker](#acme-circuit-breaker)
- [HTTP 429 and retry behavior](#http-429-and-retry-behavior)
- [Failure handling, reliability, and recovery](#failure-handling-reliability-and-recovery)
- [Trade-off and implementation summary](#trade-off-and-implementation-summary)

## Evidence and scope

The implementation evidence is drawn from the API host, `Payments.Api`, `Payments.Application`, `Payments.Infrastructure`, EF migrations, tests, deployment files, the repository [README](README.md), the project [README](Zapper_Technical_Test/README.md), and the [solution notes](Zapper_Technical_Test/SOLUTION.md). Main entry points are [Program.cs](Zapper_Technical_Test/Program.cs), [Zapper_Technical_Test.csproj](Zapper_Technical_Test/Zapper_Technical_Test.csproj), [the unit test project](Zapper_Technical_Test/Payments.Tests/Payments.Tests.csproj), [the live-test project](Zapper_Technical_Test/Payments.LiveTests/Payments.LiveTests.csproj), [the test runner](Zapper_Technical_Test/run-tests.ps1), [Dockerfile](Zapper_Technical_Test/Dockerfile), and [docker-compose.yml](Zapper_Technical_Test/docker-compose.yml).

The root README also points reviewers to [Design_Rational_Readme.pdf](Design_Rational_Readme.pdf) and [AI_Code_Use_Rational.pdf](AI_Code_Use_Rational.pdf). The available file reader exposed their compressed PDF streams rather than readable text, so their contents could not be verified and are not used as evidence here. The design rationale below is based on the source and readable Markdown; the PDFs remain an unreviewed documentation limitation.

The diagrams below describe implemented request paths, not a fully isolated Clean Architecture design. Several abstractions and behaviors are present, but not every capability named in the task or in the solution notes is present in code. The explicit gaps and documentation discrepancies are recorded where relevant.

## Architecture and dependency flow

The application is one ASP.NET Core web project organized into API, application, and infrastructure folders, plus separate test and Acme-stub projects. These are source-code boundaries, not independently built application assemblies: all three production areas compile into the same web project. `Program.cs` composes the web host and calls `AddInfrastructure`; `Payments.Api` maps HTTP concerns, application services coordinate payment use cases, and infrastructure contains EF Core, PostgreSQL, repository implementations, Acme HTTP integration, configuration and hosting components.

```mermaid
flowchart LR
    Caller[HTTP clients and Acme callbacks] --> API[Payments.Api endpoints and middleware]
    API --> App[Payments.Application services and DTOs]
    App --> AppContracts[Application service and provider interfaces]
    App --> InfraTypes[Infrastructure domain entities and repository contracts]
    AppContracts --> Infra[Infrastructure adapters and DI composition]
    InfraTypes --> Infra
    Infra --> EF[EF Core DbContext and migrations]
    EF --> DB[(PostgreSQL)]
    Infra --> HTTP[Typed HttpClient, rate limiter, circuit breaker]
    HTTP --> Acme[Acme provider]
    HTTP -. local/test target .-> Stub[AcmeStub project]
    Host[Program.cs] --> API
    Host --> Infra
```

**What / how.** The API depends on service interfaces such as `IPaymentService`; services orchestrate repositories, `IUnitOfWork`, payment entities/rules and `IAcmePayService`; concrete repositories and EF adapters implement persistence. The composition root lives in [Program.cs](Zapper_Technical_Test/Program.cs) and [DependancyInjection.cs](Zapper_Technical_Test/Payments.Infrastructure/DependencyInjection/DependancyInjection.cs).

**Why / benefits.** Keeping HTTP endpoint code small and delegating payment orchestration makes the business flow easier to test without an HTTP server. The Acme interface and service interfaces provide seams for unit tests and provider replacement. The separate PostgreSQL live tests validate the actual persistence and HTTP path.

**Trade-offs / alternatives.** The layering is not strict dependency inversion: application services import infrastructure domain/entity and repository namespaces, and repository interfaces themselves are declared in `Payments.Infrastructure/Repositories`. Folders do not enforce compile-time boundaries because production code is one project. A strict alternative would place domain and persistence ports in inward-facing projects and put EF/provider adapters in outer projects; that would add project/build structure and migration effort. Alternatively, a smaller service could use `DbContext` directly and avoid repository wrappers.

**Implementation.** See [PaymentService.cs](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [PaymentNotificationService.cs](Zapper_Technical_Test/Payments.Application/Services/PaymentNotificationService.cs), [IPaymentService.cs](Zapper_Technical_Test/Payments.Application/Interfaces/IPaymentService.cs), [IPaymentRepository.cs](Zapper_Technical_Test/Payments.Infrastructure/Repositories/IPaymentRepository.cs), [PaymentRepository.cs](Zapper_Technical_Test/Payments.Infrastructure/Repositories/PaymentRepository.cs), and the [DI registration](Zapper_Technical_Test/Payments.Infrastructure/DependencyInjection/DependancyInjection.cs).

## .NET target and support lifecycle

**Observed target.** The web project and both test projects target `net8.0`; EF Core packages are `8.0.34`, and the PostgreSQL provider is `Npgsql.EntityFrameworkCore.PostgreSQL` `8.0.11`. The repository documentation also identifies the implementation as .NET 8. This records the assignment's selected framework target; it does not imply a different historical requirement than the repository evidences.

**Current official support status (checked 29 November 2026).** Microsoft's [official .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy) and the [version lifecycle table](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) list .NET 8 as out of support, with end of support on **10 November 2026**. The table lists .NET 11 as released and actively supported from **10 November 2026** (STS, end of support **14 November 2028**). It also lists .NET 10 as active LTS, ending **14 November 2028**. The policy states that LTS receives three years and STS two years of support, and that installations must remain current on servicing updates.

**What / why.** .NET 8 is the framework this implementation targets. It provides the platform used by the ASP.NET Core host, EF Core 8, C# code and deployment artifacts; matching the target and package major versions keeps runtime and libraries aligned.

**Lifecycle impact and migration need.** As of the check date, .NET 8 no longer receives Microsoft security or servicing fixes. For a maintained deployment, plan migration to a currently supported release. .NET 10 is the available LTS choice; .NET 11 is the newer STS option for teams accepting its shorter support track. This lifecycle fact does not change what the project targets or the assignment implementation.

**Migration considerations / alternatives.** Update each production and test target framework coherently; move EF Core and Npgsql to compatible supported versions; check FastEndpoints and AWS SDK compatibility; review behavior changes and nullable/analyzer warnings; regenerate or validate EF migrations; update Docker base images, CI/test runtimes, deployment documentation and the systemd runtime; then run unit, PostgreSQL integration and end-to-end tests. A framework-dependent deployment must have the supported runtime installed; a self-contained deployment must be republished to carry the updated runtime. Staying on `net8.0` preserves current assignment compatibility but does not restore Microsoft support.

**Implementation.** [The web project target and package versions](Zapper_Technical_Test/Zapper_Technical_Test.csproj), [unit tests](Zapper_Technical_Test/Payments.Tests/Payments.Tests.csproj), and [live tests](Zapper_Technical_Test/Payments.LiveTests/Payments.LiveTests.csproj).

## EF Core and PostgreSQL persistence

**What / how.** EF Core is the ORM and persistence mechanism. [ZapperDBContext](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs) exposes entity sets and configures keys, relationships, indexes, maximum lengths and the `Payment.Version` concurrency token. DI configures `UseNpgsql`. The [migration](Zapper_Technical_Test/Migrations/20261127074647_Inital_Create.cs) creates the PostgreSQL tables, foreign keys and indexes; a later [migration](Zapper_Technical_Test/Migrations/20261127082105_Add_Application_Logs.cs) adds application logging storage. Repositories express reads as EF LINQ queries and use async operations with cancellation tokens.

**Why / benefits.** EF maps the payment/customer/sub-merchant/card relationships and allows the code to use one persistence API for queries and writes. The migration and model snapshot make schema changes reviewable and repeatable. Database constraints, rather than only an in-memory pre-check, enforce uniqueness under concurrent requests.

**Transactions and consistency.** `EfUnitOfWork.ExecuteInTransactionAsync` opens and commits an EF database transaction. Callback handling uses it to commit the notification row, payment state mutation and payment event as one unit. Payment creation is intentionally persisted as `Pending` before the outbound Acme request, then the provider result/event is saved separately; the external HTTP call is not held inside a database transaction. This preserves a durable transaction identifier for recovery, but cannot atomically commit both PostgreSQL and Acme. Unique indexes and optimistic concurrency help with races; a callback transaction does not make the later external operation atomic.

**Performance and alternatives.** EF Core reduces hand-written mapping and makes the relational model explicit, but adds tracking and query-shape costs. Most read paths are purpose-built repository queries; `GetEventSummaryRowsAsync` projects matching event rows in SQL and the daily-summary service groups them in memory, so a very large date range may increase application memory/CPU. Direct SQL or a reporting aggregate/materialized view could be alternatives for hot, high-volume paths, at the cost of more provider-specific SQL and maintenance. No direct SQL query path is evident in the reviewed payment repositories.

**Schema and startup caveat.** The repository contains EF migrations and `Program.cs` can call `Database.MigrateAsync` when `Database:MigrateOnStartup` is enabled (default false). `SeedData.InitialiseAsync` uses `EnsureCreatedAsync`, which is a separate schema-creation path and is not interchangeable with migrations. Although `Program.cs` reads `Database:InitialiseOnStartup` and the README says schema/seed data are created on startup, the runtime code reviewed does not call `SeedData.InitialiseAsync`; its startup branch therefore does not initialize schema or seed data through that helper. Treat automatic seed creation as unverified and align the implementation and deployment documentation before relying on it.

**Implementation.** [DbContext/model configuration](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs), [EF unit of work](Zapper_Technical_Test/Payments.Infrastructure/Persistence/EfUnitOfWork.cs), [repositories](Zapper_Technical_Test/Payments.Infrastructure/Repositories/PaymentRepository.cs), [initial migration](Zapper_Technical_Test/Migrations/20261127074647_Inital_Create.cs), [seed helper](Zapper_Technical_Test/Payments.Infrastructure/Persistence/SeedData.cs), and [startup behavior](Zapper_Technical_Test/Program.cs).

## FastEndpoints and HTTP API

**What / how.** FastEndpoints is registered with `AddFastEndpoints()` and `UseFastEndpoints()`. Endpoints are classes organized by feature and route: create/status/report payment endpoints and callback endpoints. They bind request DTOs and call application service interfaces; response DTOs are returned using `Send.*Async`. The API has a direct minimal-route health check, so the repository uses both FastEndpoints and a small Minimal API surface.

**Validation.** The request/response DTOs are explicit, but no FastEndpoints validator classes or fluent validation rules are present in the reviewed source. `PaymentService.ValidateRequest` checks non-empty customer/merchant IDs, positive amount and a parseable non-empty `AppPaymentId`; channel validation is in `BuildAcmeRequest`. Callback input checks are in `PaymentNotificationService`. The endpoint maps `ArgumentException` to 400 and `InvalidOperationException` to 422 for create; callbacks map malformed data to 400, invalid authentication to 401 and an unmatched payment to 404.

**AuthN/AuthZ.** The inspected payment, reporting and callback endpoints explicitly call `AllowAnonymous()`. The callback handlers then authenticate manually: Basic credentials for Payment Advice and HMAC-SHA256 for Switch. The host does not register ASP.NET authentication/authorization middleware or endpoint policies in the reviewed `Program.cs`; caller authentication for payment/status/report routes is explicitly out of scope in the create endpoint. This is a material security boundary, not a claim that the API is generally authenticated.

**Why / benefits / trade-offs.** The existing choice gives the repository focused endpoint classes with per-route request/response types and a clean delegation seam to services. There is no recorded code-backed rationale comparing FastEndpoints with Minimal APIs or MVC controllers, so no particular selection motive is asserted. Minimal APIs and controllers are viable alternatives; changing frameworks would trade current endpoint conventions for a different ASP.NET programming model and require route/validation/test migration. FastEndpoints does not remove the need to define validation and authorization policies explicitly.

**Swagger caveat.** `FastEndpoints.Swagger` is referenced by the project, but the reviewed startup code only registers FastEndpoints and does not show Swagger/OpenAPI middleware or document registration. Package presence alone does not establish that an API document is served.

**Implementation.** [Create endpoint](Zapper_Technical_Test/Payments.Api/Endpoints/Payments/CreatePaymentEndpoint.cs), [status endpoint](Zapper_Technical_Test/Payments.Api/Endpoints/Payments/GetPaymentStatusEndpoint.cs), [Payment Advice endpoint](Zapper_Technical_Test/Payments.Api/Endpoints/Notifications/PaymentAdviceEndpoint.cs), [Switch callback endpoint](Zapper_Technical_Test/Payments.Api/Endpoints/Notifications/SwitchTransactionStatusEndpoint.cs), [request DTO](Zapper_Technical_Test/Payments.Application/DTOS/Payments/CreatePaymentRequestDto.cs), and [host registration](Zapper_Technical_Test/Program.cs).

## Middleware, security, and observability

**Pipeline order / why.** The host applies forwarded-header processing first; buffers callback request bodies so the exact bytes can be checked after DTO binding; installs the default exception handler; logs each request; tracks/rejects traffic during graceful shutdown; and then invokes FastEndpoints. Health endpoints are mapped separately. This order makes the original forwarded scheme/address available downstream, preserves callback bytes for HMAC verification, turns unhandled failures into a JSON 500, and lets shutdown handling wrap application requests.

**Security controls present.**

- Payment Advice uses HTTP Basic credentials; Switch uses Base64 HMAC-SHA256 over the exact raw body and `CryptographicOperations.FixedTimeEquals`.
- Acme outbound requests use a bearer token configured on the typed `HttpClient`.
- Production secrets may be loaded from AWS Secrets Manager; environment variables are added afterwards and can override them. The README warns against committing database credentials.
- Request logging records method, path, status, duration and trace ID, not request/response bodies.
- The database also stores Acme request/response payloads in `AcmeRequestLogs`. The writer persists the serialized payment request without visible field redaction; that request contains the stored-card token. This differs from `SOLUTION.md`'s statement that payment request bodies are not logged. Protect this table and its access/retention accordingly. Audit-write failures are logged and swallowed, so provider auditing is best-effort.

**Observability / limitations.** `UseRequestLogging` emits one structured request log line and `DatabaseLoggerProvider`/`DatabaseLogFlushHostedService` persist structured application logs asynchronously. `AcmeRequestLogs` capture provider request/response payload, status, latency and error. Health reports liveness separately from database connectivity/readiness and shutdown draining. These mechanisms do not show distributed tracing export, metrics dashboards, alerting, or a global caller identity system. Forwarded headers clear trusted proxy lists, so deployment must ensure only trusted proxies can supply these headers. No HTTPS redirection/HSTS or general user auth policy is visible in the reviewed pipeline.

**Middleware versus endpoint/service responsibilities.** Middleware is for cross-cutting request processing (proxy headers, raw-body buffering, exceptions, request logging and draining). Endpoint handlers authenticate callbacks, map HTTP statuses and hand off work; application services validate business input and apply payment rules; the persistence/provider adapters perform database and HTTP I/O. Keeping callback authentication explicit makes behavior testable, but using `AllowAnonymous` requires deployment controls and correctly configured callback credentials/signatures.

**Alternatives.** ASP.NET Core authentication/authorization middleware and endpoint policies could centralize caller authentication and authorization; built-in logging/diagnostics or an external telemetry provider could replace custom request/database logging. Those alternatives add configuration or operational dependencies but make shared policy/monitoring more uniform. They are not enabled in the reviewed host.

**Implementation.** [Pipeline and health checks](Zapper_Technical_Test/Program.cs), [request logging](Zapper_Technical_Test/Payments.Api/RequestLoggingExtensions.cs), [graceful-shutdown middleware](Zapper_Technical_Test/Payments.Api/GracefulShutdownMiddleware.cs), [callback authenticator](Zapper_Technical_Test/Payments.Application/Security/CallbackAuthenticator.cs), [database logger provider](Zapper_Technical_Test/Payments.Infrastructure/Logging/DatabaseLoggerProvider.cs), and [Acme audit writer](Zapper_Technical_Test/Payments.Infrastructure/Persistence/EfAcmeRequestLogWriter.cs).

## Services, interfaces, and dependency injection

**What / how.** Application services implement payment creation, status lookup, notifications, reconciliation and daily summaries. Interfaces (`IPaymentService`, `IPaymentStatusService`, `IPaymentNotificationService`, `IPaymentReconciliationService`, `IAcmePayService`, `IUnitOfWork`) are injected rather than constructing their collaborators directly. EF repositories and the Acme client are composed in `AddInfrastructure`.

**DI lifetimes.** `AddDbContext` and repositories, unit of work, payment services and the `IAcmePayService` decorator are scoped. The typed `AcmePayService` is created through `IHttpClientFactory`; its delegating rate-limit handler is transient. `AcmeRateLimiter`, `AcmeCircuitBreaker`, request tracker, database log sink/provider and `TimeProvider.System` are singleton/process-wide. Hosted services run reconciliation, database log flushing and graceful-shutdown work. The singleton EF audit writer creates a fresh DI scope for each database write rather than capturing a scoped `DbContext`.

**Benefits / trade-offs.** Interfaces make unit-level collaboration substitutable and enable Moq-based tests; scoped persistence shares a `DbContext` and unit of work within a request; singleton breaker and limiter share state across requests in one process. The singleton state is not distributed across service instances. Also, several application services depend on infrastructure entities/options and repository contracts, so the interfaces do not by themselves guarantee a pure inward dependency graph. Adding an interface for every internal class would increase indirection without necessarily improving the existing test seams. `Payments.Tests` uses Moq for unit tests; `Payments.LiveTests` hosts the API with `WebApplicationFactory`, starts a PostgreSQL Testcontainers instance and launches the Acme stub process, giving the HTTP and persistence paths a real integration seam.

**Implementation.** [Service registrations and lifetimes](Zapper_Technical_Test/Payments.Infrastructure/DependencyInjection/DependancyInjection.cs), [application interfaces](Zapper_Technical_Test/Payments.Application/Interfaces), [payment service](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [unit tests with mocks](Zapper_Technical_Test/Payments.Tests/PaymentServiceTests.cs), and [live-test fixture](Zapper_Technical_Test/Payments.LiveTests/LiveTestFixture.cs).

## Repository pattern and unit of work

**What / how.** Repositories provide payment-specific lookups, stale in-flight queries, event writes and event-summary projections; customer loading includes stored cards; notification persistence checks/inserts external event IDs. `IUnitOfWork` provides save, transaction and failed-tracking reset operations; `EfUnitOfWork` implements it with the shared `ZapperDBContext`.

**Why / benefit.** This implementation gives services a persistence vocabulary based on payment actions rather than exposing every `DbSet` operation. It is a useful test seam where repositories are mocked, while EF-backed integration tests cover the actual database. Unique database indexes remain the final race-safe constraint and are not replaced by a repository pre-check.

**Trade-offs / alternatives.** Repositories are thin wrappers around EF queries and entities; their interfaces live under Infrastructure and application code imports that namespace. Given one persistence provider, injecting `DbContext` directly or using a smaller query/write port would remove wrappers and duplicate abstractions. Conversely, repositories become more valuable if multiple persistence implementations or domain-specific query semantics are introduced. A generic CRUD repository is not used and would obscure the specific query needs.

**Implementation.** [Payment repository interface](Zapper_Technical_Test/Payments.Infrastructure/Repositories/IPaymentRepository.cs), [payment repository implementation](Zapper_Technical_Test/Payments.Infrastructure/Repositories/PaymentRepository.cs), [other repositories](Zapper_Technical_Test/Payments.Infrastructure/Repositories/OtherRepositories.cs), [unit-of-work interface](Zapper_Technical_Test/Payments.Application/Interfaces/IUnitOfWork.cs), and [EF implementation](Zapper_Technical_Test/Payments.Infrastructure/Persistence/EfUnitOfWork.cs).

## UUIDv7, application keys, and RRN

**What / how.** The app uses `Medo.Uuid7.NewGuid()` for generated identifiers including payment IDs, Acme transaction IDs, provider message IDs, payment-event IDs, notification IDs and Acme request-log IDs. `AppPaymentId` is different: it is supplied by the caller as a GUID and parsed/validated by the service. Fixed seed IDs are literal constants. RRN is not a UUID: payment creation chooses a 12-digit number using `Random.Shared.NextInt64`, stores it as both `OrderNumber` and `RetrievalReferenceNumber`, and relies on a unique database index; collisions are retried up to three insert attempts.

**Why / benefits.** UUIDv7 embeds a timestamp-ordered portion, so generated IDs generally sort closer to creation time and can have better B-tree insertion locality than fully random UUIDv4 identifiers. UUIDs are generated without a centralized database sequence and can be created on multiple application instances. A UUID avoids exposing a simple sequential integer count, while still being an identifier rather than an authorization secret.

**Trade-offs / alternatives.** UUIDv7 reveals approximate generation time and remains linkable as a stable identifier; do not treat it as confidential or use it as an access token. Clock differences can affect ordering, and UUID indexes are wider than integer keys. UUIDv4 reduces time information but has random index insertion; database-generated integers are compact and well ordered but sequential and centrally allocated. The external 12-digit RRN is account-wide unique per the code comments and schema, but `Random.Shared` is not a cryptographic random-number generator and RRN uniqueness is probabilistic until the database constraint accepts it.

**Implementation.** [Payment fields and state logic](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities/Payment.cs), [UUID generation and RRN creation](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [event IDs](Zapper_Technical_Test/Payments.Application/Services/PaymentEventFactory.cs), [unique indexes](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs), and [schema](Zapper_Technical_Test/Migrations/20261127074647_Inital_Create.cs).

## Medo.Uuid7 dependency

**Exact package and purpose.** The package reference is **`Medo.Uuid7`**, version **2.0.0**, not a generic package named "Medop". The [NuGet package](https://www.nuget.org/packages/Medo.Uuid7) and its [upstream repository](https://github.com/medo64/Medo.Uuid7) describe a .NET UUID version 7 implementation (with UUIDv4 support); the application specifically calls `Medo.Uuid7.NewGuid()` and stores the result in `Guid` properties.

**Why / benefits.** It supplies UUIDv7 generation on the project's .NET 8 target and supports time-oriented internal identifiers without inventing a local UUID algorithm. The package's documented time-ordered format suits database keys and ordering better than the random UUID generation exposed by `Guid.NewGuid()`.

**Trade-offs / alternatives.** It is an external dependency, so package availability, maintenance, licensing, security advisories and version compatibility are part of the supply-chain and upgrade surface. .NET 9 and later include native UUIDv7 creation APIs; when migrating framework versions, compare the exact ordering/monotonicity semantics and test generated version/serialization before removing the dependency. UUIDv4 remains an alternative when timestamp disclosure and index locality are not desired.

**Implementation.** [Package reference](Zapper_Technical_Test/Zapper_Technical_Test.csproj); observed call sites include [PaymentService](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [PaymentEventFactory](Zapper_Technical_Test/Payments.Application/Services/PaymentEventFactory.cs), [notification persistence](Zapper_Technical_Test/Payments.Application/Services/PaymentNotificationService.cs), and [Acme audit persistence](Zapper_Technical_Test/Payments.Infrastructure/Persistence/EfAcmeRequestLogWriter.cs).

## Idempotency and duplicate handling

**Payment request key.** The caller supplies `AppPaymentId`; the service parses it to `Guid` and looks for an existing payment before processing. If found, it returns that payment without another Acme submission. A unique index on `Payments.AppPaymentId` protects concurrent requests; if the insert loses a uniqueness race, the service clears EF tracking, reads the winner and returns it. The created payment is persisted before calling Acme.

**Callback keys.** Switch callbacks use the provider's `TransactionUUID`. Payment Advice has no separate event ID in the DTO, so the service derives a string key from `TransactionID`, `RequestType`, `TransactionStatus`, `ResponseCode` and RRN. `Notifications.ExternalEventId` has a unique index. Within the callback transaction, the service checks for an existing notification, applies work, and stores the notification/payment-event changes. A concurrent duplicate that loses the unique-index race is considered processed if the key now exists.

**Why / benefits.** Payment idempotency is essential when a caller retries after a timeout or loses the response: the application must not create another charge for the same logical request. Callback idempotency protects repeated provider deliveries and concurrent callback handling. PostgreSQL uniqueness is the final cross-request guard; an in-memory check alone would be racy.

**Failure semantics / limitations.** A repeated `AppPaymentId` is treated as the same operation without comparing the repeated request's amount/customer/merchant to the original; changed payloads still return the stored payment. The Advice key uses only the listed fields, so variations outside that tuple are treated as the same event. Keys are retained in the payment/notification tables with no expiry policy shown. An unmatched payment is not recorded as a processed notification; callback endpoints return 404 so the provider can retry. A failed transactional write is rethrown unless the unique key now exists, allowing a non-200 response and provider retry.

**Alternatives.** A dedicated idempotency table could record request fingerprints, response snapshots, lifecycle/expiry and mismatched-payload errors. The current unique business-key approach is simpler and directly tied to payment and notification records, but exposes less explicit idempotency metadata.

**Implementation.** [Payment orchestration and create race handling](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [callback dedupe and transaction](Zapper_Technical_Test/Payments.Application/Services/PaymentNotificationService.cs), [unique indexes](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs), [duplicate-request unit test](Zapper_Technical_Test/Payments.Tests/PaymentServiceTests.cs), and [live duplicate tests](Zapper_Technical_Test/Payments.LiveTests/LivePaymentFlowTests.cs).

## RRN terminology and use

The request calls this an "RRV key"; the repository code and docs use **RRN**, meaning **Retrieval Reference Number** (`RetrievalReferenceNumber`). No `RRV` property or separate RRV-key implementation was found, so this section describes the RRN and does not assume an additional identifier.

**What / how.** The payment entity describes RRN as the first 12 characters of `OrderNumber`; the current creation code sets both fields to the same generated 12-digit string. A unique index enforces RRN uniqueness. Payment Advice can find a payment by Acme `TransactionID` first and fall back to RRN; Switch reversal/refund callbacks locate the payment by RRN. Advice also checks that the returned RRN matches the stored value. The RRN is included in Acme request construction and logs.

**Purpose / trade-offs.** It is a provider-facing reconciliation/correlation reference, distinct from `AppPaymentId` (client retry identity), `PaymentId` (local record key) and `AcmeTransactionId` (stable provider transaction ID). It lets callbacks and operations correlate a provider/switch event with a local payment. It is not used as the primary idempotency key for payment creation and should not be treated as an authentication credential. A short numeric namespace is easier to exchange with payment systems but has a collision risk that requires the database uniqueness constraint and retry handling.

The notification payload preserves the callback data containing the RRN, but `PaymentEvent` has no dedicated RRN column: its external ID is a provider event ID or the derived Payment Advice dedupe key. RTTQ reconciliation queries by `AcmeTransactionId`, not by RRN. Alternatives include using a provider-issued RRN or storing an additional independently indexed reconciliation reference; neither is indicated by the current implementation.

**Implementation.** [RRN and OrderNumber properties](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities/Payment.cs), [generation and provider request](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [callback lookup](Zapper_Technical_Test/Payments.Application/Services/PaymentNotificationService.cs), and [database constraint](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs).

## Payment lifecycle and end-to-end flow

**What / why.** `PaymentService` coordinates one payment submission while storing a durable local state before external I/O. This is important because a timeout or process termination does not prove that the acquirer failed to receive or authorize the request. The stable Acme transaction ID is reused for RTTQ reconciliation rather than silently creating a new transaction.

```mermaid
sequenceDiagram
    autonumber
    actor Client
    participant API as FastEndpoints API
    participant Svc as PaymentService
    participant DB as PostgreSQL via EF
    participant Breaker as Acme circuit breaker
    participant Limit as Acme rate limiter
    participant Acme as Acme provider
    participant Reconcile as Reconciler / RTTQ

    Client->>API: POST /api/payments (AppPaymentId, customer, merchant, amount)
    API->>Svc: CreatePaymentAsync
    Svc->>Svc: Validate fields; look up AppPaymentId
    alt Existing payment
        Svc-->>API: Existing payment; do not resubmit
    else New payment
        Svc->>DB: Save Pending payment + PaymentCreated event
        Svc->>Svc: Build request with stable TransactionID and RRN
        Svc->>Breaker: SubmitPaymentAsync
        Breaker->>Limit: HTTP request
        Limit->>Acme: POST payment (rate-limited; retry 429 per policy)
        alt Definitive response
            Acme-->>Limit: HTTP success + response code
            Limit-->>Breaker: Response DTO
            Breaker-->>Svc: Response
            Svc->>Svc: Map code/state through payment rules
            Svc->>DB: Save response fields, state and PaymentEvent
        else Timeout, transport loss, or provider 5xx
            Acme--xLimit: Timeout or connection lost
            Limit-->>Breaker: Exception propagates
            Breaker-->>Svc: Outcome may be unknown
            Svc->>DB: Best-effort save Unknown + timeout event
            Svc->>Reconcile: Later RTTQ using original TransactionID
            Reconcile->>DB: Apply state/event if legal
        end
        opt Advice or Switch callback arrives
            Acme->>API: Callback (Basic or HMAC authenticated)
            API->>Svc: Process notification
            Svc->>DB: One transaction: notification + state + event
        end
    end
    API-->>Client: HTTP 200 response DTO (includes payment status/message)
```

**Request validation and construction.** The service validates IDs, positive amount and GUID `AppPaymentId`, then loads the customer, sub-merchant and first stored card. It creates a 12-digit RRN and a UUIDv7 `PaymentId` and `AcmeTransactionId`, records `Pending` and a `PaymentCreated` event, then builds an Acme card-not-present request using the token, merchant information, ZAR currency, amount in minor units, channel and 40-character card acceptor name. `Channel` is validated while building this request, after the `Pending` row has already been saved; an invalid channel is therefore returned as 400 by the endpoint but can leave a pending payment for later reconciliation.

**Provider result and state transitions.** HTTP response code `"00"` is treated as approval. A response marked `Processing` remains unresolved; a definitive non-approval response becomes `Declined`. A timeout, transport failure, unreadable 2xx body or provider 5xx produces `Unknown` because the provider may have processed the payment. A provider 4xx is treated as a definitive rejection (including a 429 after its configured retries); an Acme RRN conflict maps to E09 and an open breaker to E50. The create endpoint returns its DTO with HTTP 200 after normal service outcomes, including declined/unknown statuses; it only maps caught argument errors to 400 and invalid operations to 422.

**Reconciliation and callback completion.** A status GET invokes RTTQ immediately for `Pending`, `Processing` or `Unknown` payments. A background `StalePaymentReconciler` scans old in-flight payments every configured interval and queries RTTQ with the original transaction ID. An RTTQ 404 is retried during the not-found grace window and then closes as declined. Payment Advice and Switch callbacks can also complete or reverse/refund the local state. Legal transitions are centralized in `PaymentRules`; ignored late/out-of-order updates are recorded as ignored events rather than overwriting final states.

**Reliability trade-offs.** Persist-first avoids losing the provider transaction ID but cannot atomically commit the provider and database. There is no transactional outbox, broker, distributed lock/lease for reconciliation, or external provider compensation workflow in the reviewed implementation. Multiple instances can query the same stale payment; optimistic concurrency protects the local row update but does not prevent duplicate RTTQ calls. This pattern relies on provider idempotency/reconciliation and durable local records rather than exactly-once network delivery.

**Implementation.** [Payment service](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [payment state rules](Zapper_Technical_Test/Payments.Infrastructure/Domain/PaymentRules.cs), [status-triggered RTTQ](Zapper_Technical_Test/Payments.Application/Services/PaymentStatusService.cs), [scheduled reconciler](Zapper_Technical_Test/Payments.Application/Services/StalePaymentReconciler.cs), [RTTQ reconciliation](Zapper_Technical_Test/Payments.Application/Services/PaymentReconciliationService.cs), and [Acme stub scenarios](Zapper_Technical_Test/README.md#demo-scenarios-stub-behaviour-is-driven-by-the-amount-in-cents).

## Payment events and notifications

**What / how.** `PaymentEvents` contains an event UUID, payment FK, event type, previous/new status, amount, currency, optional external event ID, event timestamp and record timestamp. The factory creates UUIDv7 event IDs and normalizes provider event times to UTC. The repository indexes payment ID, event time and external event ID. Creation, Acme responses/timeouts, Advice, reversal/refund and ignored state changes are recorded by services. The daily summary reads event rows for a UTC date and groups totals by sub-merchant and currency.

`Notifications` stores the callback type, derived/provider external ID, payload, signature-valid and processing flags, optional processing error, and receive/process timestamps. For accepted callbacks, notification storage, payment update and event insertion share a transaction. Duplicate event IDs are enforced uniquely on `Notifications`; `PaymentEvents.ExternalEventId` is indexed but not unique.

**Why / benefits.** The event history provides an audit trail of state changes and a basis for daily outcome totals; notification payloads support diagnosing callback parsing, duplicate and reconciliation issues. `EventDateTimeUtc` and `RecordedAtUtc` distinguish the event's provider time from when the service recorded it, useful for late/out-of-order callbacks.

**Trade-offs / limits.** Event rows are append-only by service convention, not a database-enforced immutable log. There is no explicit sequence/aggregate version on events, and ordering by event timestamp alone may not resolve ties or clock skew. The event external ID index is non-unique; dedupe is enforced through the notification table. Invalid authentication is rejected before accepted-notification persistence, and unknown-payment callbacks return 404 without a stored notification, despite comments describing notifications as useful for investigating these cases. `PaymentEvent` is an operational state history, not a full provider payload journal or accounting ledger. The daily summary groups projected rows in application memory.

**Alternatives.** A transactional outbox/event broker can decouple downstream consumers but adds operational infrastructure and delivery semantics. For immutable audit requirements, add restrictive database permissions/retention controls or an external append-only store. For high-volume reporting, aggregate in SQL or maintain a reporting projection and reconcile it against source events.

**Implementation.** [PaymentEvent entity](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities/PaymentEvent.cs), [Notification entity](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities/Notification.cs), [event factory](Zapper_Technical_Test/Payments.Application/Services/PaymentEventFactory.cs), [notification service](Zapper_Technical_Test/Payments.Application/Services/PaymentNotificationService.cs), [schema/indexes](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs), and [daily summary](Zapper_Technical_Test/Payments.Application/Services/DailyPaymentSummaryService.cs).

## Accounting scope: double-entry is not implemented

**Observed behavior.** The schema stores payment amount, optional authorized amount, cumulative refunded amount, currency and payment status; payment events record event amounts and status transitions. Refund/reversal callbacks update payment status and refund totals. There are no account, journal, ledger-entry, debit, credit or balancing-total entities/services/tables in the reviewed implementation.

**What / why / impact.** This is a payment integration and status/reconciliation model, not an accounting subledger. Payment events provide an audit trail of payment lifecycle events but do not represent balanced accounting postings. Therefore one cannot derive or assert that debits equal credits, that each payment's accounting entries commit atomically, or that ledger reconciliation is performed.

**Alternatives / future design.** A double-entry extension would need a chart/account model, immutable journal/entry records, explicit debit/credit amounts with currency, a transaction-level balanced-entry invariant enforced before commit, and reconciliation against settlement/bank/provider records. Posting journal entries in the same DB transaction as the corresponding accepted payment event would preserve local consistency; an outbox could publish committed ledger events. These are design alternatives only, not current functionality.

**Implementation evidence.** [Payment entity](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities/Payment.cs), [PaymentEvent entity](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities/PaymentEvent.cs), [EF model](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs), and [migration table definitions](Zapper_Technical_Test/Migrations/20261127074647_Inital_Create.cs).

## Acme circuit breaker

**What / how.** `AcmeCircuitBreaker` is a custom, lock-protected, process-wide state machine: `Closed`, `Open`, `HalfOpen`. Defaults are five consecutive failures and a 30-second open period, clamped to at least one. After the duration it admits a single probe; success closes/resets it and failure reopens it. Concurrent calls while the probe is in flight fail fast. `CircuitBreakingAcmePayService` decorates payment and RTTQ calls.

**Failure classification.** `AcmeTimeoutException`, `HttpRequestException` and HTTP 5xx count as failures. Other `AcmeApiException` responses (including 4xx, 409 and a final 429) count as successful contact with Acme, then are rethrown. Caller cancellation or other unclassified exceptions release a half-open probe without counting a failure. A successful RTTQ 404 (`null`) is a successful provider call to the breaker.

**Why / benefits / trade-offs.** It limits repeated calls to a failing provider and reduces pressure on request threads/connections; the open path fails fast and includes a retry-after duration. A custom implementation avoids another runtime dependency and uses `TimeProvider` for testable elapsed-time behavior. However, the breaker is only shared inside one process, not across deployment instances, and its failure count is consecutive rather than a rolling rate window. It does not itself queue work or guarantee recovery; the caller records the payment as declined when the breaker prevents a new payment submission, while reconciliation skips during open state.

**Alternatives.** A maintained resilience library can provide standard circuit-breaker, timeout and telemetry policies; a distributed breaker could share state but adds coordination and availability dependencies. Tests cover opening, fast-fail, half-open single probe, close-on-success and reopen-on-failure.

**Implementation.** [Breaker state machine](Zapper_Technical_Test/Payments.Application/Services/AcmeCircuitBreaker.cs), [decorator](Zapper_Technical_Test/Payments.Application/Services/CircuitBreakingAcmePayService.cs), [default settings](Zapper_Technical_Test/Payments.Infrastructure/AcmePay/AcmePayOptions.cs), [DI wiring](Zapper_Technical_Test/Payments.Infrastructure/DependencyInjection/DependancyInjection.cs), and [breaker tests](Zapper_Technical_Test/Payments.Tests/AcmeCircuitBreakerTests.cs).

## HTTP 429 and retry behavior

**Rate limiting.** A singleton in-process token bucket allows `MaxRequestsPerSecond` tokens each second (default 18, configured below the documented Acme ceiling of 20), processes queued calls oldest-first and has a default queue capacity of 200. If its queue is full, it throws `HttpRequestException`. This is per application instance, not a shared account-wide limiter across multiple replicas.

**429 retry.** `AcmeRateLimitingHandler` buffers the request content and recreates the request for retry. It retries only HTTP 429, up to three retries after the first attempt (four total attempts at most). It reads `Retry-After` delta or date, then numeric seconds; absent/unusable values default to one second. Delays are clamped to at least 100 ms and at most five seconds. There is no exponential backoff or jitter. The same payment request, including the same Acme `TransactionID`, is reused; the code comment relies on Acme replaying a repeated transaction ID.

**Interaction / trade-offs.** The circuit breaker wraps the client and sees the final result after the 429 retry loop. A final 429 is treated as a provider response (breaker success) and mapped by `PaymentService` to a definitive rejection (`E29`), rather than an unknown payment. Rate-limit queue exhaustion is thrown before sending but propagates through the Acme service's `HttpRequestException` handling as an uncertain `AcmeTimeoutException`; the payment can consequently become `Unknown` and count as a breaker failure even though the handler did not transmit it. This classification follows the current exception mapping and should be considered when interpreting unknown payments.

**Alternatives.** Exponential backoff with jitter can reduce synchronized retries, and respecting longer provider `Retry-After` values avoids retrying early; both must be bounded by request budgets and configured provider policy. A distributed limiter is needed to enforce a strict shared account quota across replicas. No general retry policy for network errors or 5xx is implemented in this handler; uncertain submissions are reconciled via RTTQ rather than automatically resubmitted.

**Implementation.** [Rate-limiting and retry handler](Zapper_Technical_Test/Payments.Infrastructure/AcmePay/AcmeRateLimitingHandler.cs), [options](Zapper_Technical_Test/Payments.Infrastructure/AcmePay/AcmePayOptions.cs), [HTTP client setup](Zapper_Technical_Test/Payments.Infrastructure/DependencyInjection/DependancyInjection.cs), and [Acme HTTP service](Zapper_Technical_Test/Payments.Application/Services/AcmePayService.cs).

## Failure handling, reliability, and recovery

| Condition | Observed handling | Recovery / limitation |
|---|---|---|
| Invalid create fields | Service throws `ArgumentException`; endpoint returns 400. Missing customer, merchant or stored card throws `InvalidOperationException`; endpoint returns 422. | Channel is checked after the pending row has been persisted, so invalid channel can leave a stale pending payment. |
| Database failure before provider call | Initial `Pending` and `PaymentCreated` save fails; request fails before Acme submission. | Database availability is required to begin a payment. |
| Acme approval/decline response | Response fields and legal state transition are saved with a payment event. | A bounded five-second persistence token is used after provider response; if persistence still fails, service returns an unknown-outcome message and the stale row is intended to be reconciled. |
| Timeout, caller cancellation, network loss, malformed 2xx body, or provider 5xx | Outcome is treated as uncertain; the service attempts to save `Unknown`, retaining the original transaction ID. | RTTQ on a status query or by the background reconciler; callbacks may resolve it. If even the `Unknown` write fails, the durable row remains `Pending`. |
| Acme 4xx / 429 exhaustion / conflict | Treated as definitive provider rejection; payment is marked `Declined` with response/error details. 429 is retried first; conflict uses E09. | The API still returns a 200 response DTO for ordinary declined outcomes. |
| Circuit open | No provider request is made; payment is marked `Declined` with E50 for create. Reconciliation logs/skips while open. | A client retry using the same `AppPaymentId` returns the existing declined payment; no automatic resubmission path is implemented. |
| Invalid callback credentials/signature | Endpoint returns 401; invalid callback is not written to the accepted-notification table. | Correct credentials/signature are required; deployment should restrict exposure and use TLS. |
| Malformed callback | Service validation failure returns 400. | Endpoint comments describe this as non-retryable because a repeat will not repair malformed input. |
| Callback for unknown payment | Returns 404, allowing provider retry; no notification transaction is committed. | This supports out-of-order arrival but does not retain an unmatched payload for later matching. |
| Duplicate callback | Unique `ExternalEventId` plus transactional check/insert; known concurrent duplicate returns success. | Notification key quality controls the scope of deduplication. |
| Illegal/late state transition | `PaymentRules` refuses it; service records an `.Ignored` event and logs the reason. | Prevents a late approval from overriding declined/reversed/refunded state; does not provide double-entry financial correction. |
| Stale `Pending`/`Processing`/`Unknown` payment | Background service scans bounded batches and calls RTTQ; 404 waits for grace interval, then marks declined. | Per-instance workers may query the same row; optimistic concurrency resolves conflicting database updates, but no distributed claim prevents duplicate reads/calls. |
| Audit or application-log persistence fails | Acme audit writer warns and swallows errors; structured logs are queued/flushed independently. | Audit storage is best-effort and must not be assumed complete during database/logging outages. |
| Process shutdown | Health readiness returns 503 while draining; new non-health requests may be rejected with `Retry-After`; in-flight requests are counted and host shutdown has a configured timeout. | A forced termination can interrupt work; persisted in-flight states and RTTQ are the recovery mechanism. No recovery guarantee exists if both the database and provider reconciliation are unavailable. |

**Reliability decision summary.** The main strategy is persist-first, stable provider transaction IDs, durable callback deduplication, legal state transitions, bounded 429 retries, a circuit breaker, and periodic/on-demand reconciliation. This improves recovery from ambiguous external outcomes. The trade-offs are that the database and provider cannot commit atomically, some local save/audit failures are converted to an unknown result, retry policy is narrow, and concurrent reconcilers may duplicate queries. There is no implemented ledger reconciliation, outbox, distributed rate limiter, automated resubmission of ambiguous payment outcomes (outside the bounded 429 retry path), or persisted dead-letter queue in the reviewed code.

**Alternatives.** A transactional outbox with a durable worker, distributed coordination for reconciliation, explicit retry budgets, provider settlement files and a separate accounting subledger are common extensions for higher scale or stronger audit guarantees. They require new storage/operations and are not current behavior.

**Implementation.** [Payment creation and failure branches](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [Acme timeout and HTTP behavior](Zapper_Technical_Test/Payments.Application/Services/AcmePayService.cs), [callback transaction/dedupe](Zapper_Technical_Test/Payments.Application/Services/PaymentNotificationService.cs), [reconciliation service](Zapper_Technical_Test/Payments.Application/Services/PaymentReconciliationService.cs), [background loop](Zapper_Technical_Test/Payments.Application/Services/StalePaymentReconciler.cs), [payment state rules](Zapper_Technical_Test/Payments.Infrastructure/Domain/PaymentRules.cs), and [shutdown middleware](Zapper_Technical_Test/Payments.Api/GracefulShutdownMiddleware.cs).

## Trade-off and implementation summary

| Decision | Benefit | Main trade-off | Alternatives | Primary implementation |
|---|---|---|---|---|
| Feature folders for API/application/infrastructure | Easier navigation and separation of HTTP, orchestration and adapters | One production assembly; dependencies still cross inward/outward boundaries | Separate projects with domain-owned ports | [Project](Zapper_Technical_Test/Zapper_Technical_Test.csproj), [DI](Zapper_Technical_Test/Payments.Infrastructure/DependencyInjection/DependancyInjection.cs) |
| EF Core with PostgreSQL | Relational mapping, migrations, constraints and async data access | ORM/tracking overhead; summary aggregation loads selected rows into process | Targeted SQL/projections/materialized reporting | [DbContext](Zapper_Technical_Test/Payments.Infrastructure/Persistence/ZapperDBContext.cs), [migration](Zapper_Technical_Test/Migrations/20261127074647_Inital_Create.cs) |
| FastEndpoints | Endpoint-per-route request/response handlers | Explicit validator and authorization configuration remains necessary | Minimal APIs or MVC controllers | [Endpoints](Zapper_Technical_Test/Payments.Api/Endpoints) |
| Service/repository abstractions | Mockable seams and persistence-focused queries | Some wrappers are thin and interfaces live in Infrastructure | Direct `DbContext` for a smaller design; inward ports for strict inversion | [Services](Zapper_Technical_Test/Payments.Application/Services), [repositories](Zapper_Technical_Test/Payments.Infrastructure/Repositories) |
| UUIDv7 + caller `AppPaymentId` + provider RRN | Time-ordered local IDs, caller retry identity, provider correlation | UUID timestamps disclose approximate creation time; RRN is a short random namespace | UUIDv4, integer keys, dedicated idempotency table | [PaymentService](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [Payment model](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities/Payment.cs) |
| Payment event and notification tables | Lifecycle history, callback dedupe and daily reporting | Not an immutable accounting journal; raw callback audit excludes rejected/unmatched cases | Outbox, append-only audit store, ledger | [Entities](Zapper_Technical_Test/Payments.Infrastructure/Domain/Entities), [notification service](Zapper_Technical_Test/Payments.Application/Services/PaymentNotificationService.cs) |
| Custom rate limiter, retries and breaker | Provider load shaping and fast failure | Per-process scope; no jitter/exponential delay; breaker is bespoke | Distributed quota or standard resilience library | [Acme resilience](Zapper_Technical_Test/Payments.Infrastructure/AcmePay), [breaker](Zapper_Technical_Test/Payments.Application/Services/AcmeCircuitBreaker.cs) |
| Persist-before-provider and RTTQ reconciliation | Can recover ambiguous provider outcomes after process/network failure | No atomic cross-system transaction; repeated queries and unresolved cases remain possible | Outbox/provider idempotency plus reconciliation/settlement pipeline | [PaymentService](Zapper_Technical_Test/Payments.Application/Services/PaymentService.cs), [reconciliation](Zapper_Technical_Test/Payments.Application/Services/PaymentReconciliationService.cs) |
