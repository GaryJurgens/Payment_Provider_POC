# Veridian Payments Integration Service

A portfolio project. It models a payment integration service for **Veridian
Pay**, a fictional payments company. I built it as a self-directed exercise to
practise the hard parts of payment engineering. All companies, IDs, and data
are fictional.

## What it demonstrates

- Payment processing and integration with a card provider API (fictional "Acme Pay").
- FastEndpoints API, application services, and a domain-driven structure.
- Entity Framework Core with PostgreSQL.
- Idempotent payments, duplicate and out-of-order callback handling.
- Reversals, refunds, and partial refunds.
- Timeout handling and Real Time Transaction Query (RTTQ) reconciliation.
- Circuit breaker, rate limiting, and graceful shutdown.
- AWS Secrets Manager configuration and EC2 deployment samples.
- Docker-based local development, an Acme stub, and unit and integration tests.

## The scenario

A merchant app asks Veridian Pay to charge a stored customer card. Veridian
Pay calls the Acme provider, tracks the payment, and receives later callbacks
(Payment Advice and Switch notifications). The service must never double
charge, even when the network fails or messages arrive late or twice.

The requirements come from a scenario brief I wrote for myself, based on the
Acme API specification I modelled. The Acme provider is a stub in this repo.

## Where to look

1. [`docs/Design_Rationale.md`](docs/Design_Rationale.md): design choices and trade-offs.
2. [`docs/AI_Code_Use_Rationale.md`](docs/AI_Code_Use_Rationale.md): how I used AI with engineering control.
3. [`Veridian_Payments/SOLUTION.md`](Veridian_Payments/SOLUTION.md): architecture, implementation, and decisions.
4. The source code in [`Veridian_Payments/`](Veridian_Payments/).

## Run the project

The solution includes Docker configuration for the API, the Acme stub, and
PostgreSQL. From the `Veridian_Payments` folder:

1. Run `docker compose up --build`.
2. Run the tests with `run-tests.ps1` (PowerShell). See `SOLUTION.md`, section 15.
