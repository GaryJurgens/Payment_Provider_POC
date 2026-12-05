# AI-Assisted Development: Rationale

This note explains how I used AI while building the Veridian Payments
portfolio proof of concept. AI assisted implementation and analysis; it did
not replace engineering decisions, validation, or review.

## 1. Methodology

I built the project in small, defined tasks. Each task covered one component
or functional area. For each task I:

1. Defined the task and its requirements.
2. Supplied the original payment-integration brief and the Acme API
   specification.
3. Implemented the component inside the existing project structure.
4. Reviewed the result against the specification.
5. Corrected any deviations.
6. Integrated the component into the full solution.

I did not use one large prompt or a one-shot generation. Small tasks gave me
control over scope, architecture, and quality.

## 2. Multiple models

Each model has different strengths and costs, so I matched model to task:

- **Claude Sonnet:** complex reasoning, architecture analysis, technical review.
- **Gemini:** focused implementation tasks where lower cost was suitable.
- **ChatGPT:** requirement summaries and use-case analysis.

Using several models kept costs under control and avoided reliance on one tool.

## 3. Tools

- **Zoo Code (VS Code extension) with OpenRouter:** AI-assisted task
  execution. It let me switch models per task.
- **Visual Studio 2026:** full IDE for code corrections, builds, debugging, and
  final integration.

## 4. Reference standards

I gave the AI the existing project structure, the specification, coding and
naming conventions, and sample code for FastEndpoints, services, domain
components, and interfaces. I did not let it replace valid architecture or
invent new patterns without a technical reason.

## 5. Review and engineering control

I treated AI output as a working draft. Examples of corrections I made:

- Corrected the `CardAcceptorName` layout to match the specification.
- Completed the Real Time Transaction Query (RTTQ) response and reconciliation.
- Added and persisted the required Acme response fields.
- Reviewed payment lifecycle behaviour: timeouts, duplicate notifications,
  reversals, and refunds.

I kept the final technical decisions and integration under my control.

## 6. Why this approach

- Several models gave task-specific strengths.
- Small tasks limited the scope of each change.
- Strict instructions kept the code consistent.
- Review and validation reduced the risk of wrong AI output.

## 7. Conclusion

AI helped me work faster. Defined tasks, specification-driven components, and
technical review kept me responsible for the architecture, code quality, and
system behaviour. The value shown here is the review and problem-solving
process, not the use of a particular model or tool.
