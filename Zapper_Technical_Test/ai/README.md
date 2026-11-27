# AI working artifacts

## Task breakdown
1. Read assignment and Appendix A; review existing solution against it.
2. Fix gaps: card acceptor name layout, UUID v7 ids, RTTQ reconciliation, response DTO fields.
3. Add seed data, health endpoint, env-based config, graceful shutdown.
4. Acme stub (`AcmeStub/`), Dockerfiles, `docker-compose.yml`.
5. Unit tests, README.md, SOLUTION.md.

## Prompts used (summary)
- "Read the assignment PDF, look at the current solution, keep the code and general idea, make it fit the assignment. Use FastEndpoints, services, EF and Medo UUID v7."
- "Fix errors, add Dockerfile, seed data, tests, README, SOLUTION, the Acme stub, make it fit AWS secrets and AWS requirements."

## Review notes
- `CardAcceptorName` followed a guessed ISO 8583 layout → rewritten to Appendix A (23/13/2/2).
- `AcmeRttqResponseDto` was empty and RTTQ was never used → implemented lazy reconciliation in `PaymentStatusService`.
- Acme response DTO lacked `AuthCode`, `ReconID`, `AuthAmount` → added and persisted.
