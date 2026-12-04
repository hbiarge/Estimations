# Talks

> The talk outlines predate the rename of "client" to "customer" and the customer dimension in the telemetry; read "client" as "customer".

Talks about observability in .NET built on this sample, at three levels. [I1](I1-do-you-know-what-your-system-is-doing.md) is a full blueprint; the others are proposals.

| Area ↓ / Level → | Introductory | Mid | Expert |
| --- | --- | --- | --- |
| **Big picture** | [I1 · Do you know what your system is doing?](I1-do-you-know-what-your-system-is-doing.md) | [M5 · One ticket, three problems](M5-one-ticket-three-problems.md) | [E3 · Chaos as a test suite for your telemetry](E3-chaos-as-a-test-suite-for-your-telemetry.md) |
| **Tooling and platform** | [I2 · Observability from F5 with Aspire](I2-observability-from-f5-with-aspire.md) | [M3 · Dashboards and alerts as code](M3-dashboards-and-alerts-as-code.md) | [E1 · Sampling traces that last 11 minutes](E1-sampling-traces-that-last-11-minutes.md) |
| **Logs** | [I3 · Logs that answer questions](I3-logs-that-answer-questions.md) | | |
| **Traces** | | [M1 · Tracing across a bus and systems you don't own](M1-tracing-across-a-bus-and-systems-you-dont-own.md) | [E4 · Watching an async, long-running workflow](E4-watching-an-async-long-running-workflow.md) |
| **Metrics** | | [M2 · Business metrics in .NET](M2-business-metrics-in-dotnet.md) | [E2 · When your telemetry lies](E2-when-your-telemetry-lies.md) |
| **Resilience** | | [M4 · Resilience you can see](M4-resilience-you-can-see.md) | |
| **Investigation** | | | [E5 · An agent on call](E5-an-agent-on-call.md) |

**Workshop:** [W1 · Instrument, break, diagnose](W1-instrument-break-diagnose.md), 3 hours, built from I2, M1, M2 and E3.

## Suggested paths

- **Developer track:** I2, then M1, then M2.
- **Platform and SRE track:** M3, then E1, then E3, then E5.
- **One conference slot:** I1 for a general audience, M1 or E1 for a .NET-heavy one.
