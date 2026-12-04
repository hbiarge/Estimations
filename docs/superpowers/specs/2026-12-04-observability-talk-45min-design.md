# Design: a 45-minute, intermediate version of the observability talk

**Status:** approved. Items marked *(proposed)* weren't discussed yet.

## Intent

A 45-minute talk for an intermediate audience, based on [I1](../../talks/I1-do-you-know-what-your-system-is-doing.md). It recalls the foundations of observability in .NET quickly and soon reaches the intermediate concepts the sample implements.

## Goals, non-goals, anti-goals

- **Goals:** one story from start to finish; foundations done by minute 10; three concepts explored in depth, each shown in code and in a running system.
- **Non-goals:** teaching observability from zero; changing the sample's code, dashboards or alerts.
- **Anti-goals:** a tour of features; a live demo the talk can't survive without.

## Approaches considered

| Approach | Trade-off | Decision |
| --- | --- | --- |
| **A. Ticket and three problems** | One story and early depth; logs, Aspire and Grafana get no section of their own | **Chosen** |
| B. Signal by signal | Closest to I1; introductory for longer and shallow | Rejected |
| C. "Your telemetry is lying" | Surprising content; weak big picture and overlaps E2 | Rejected; its traps are the hooks inside A |

## Structure

45 minutes, of which 5 are questions *(proposed)*.

| Time | Block | Content | Shown |
| --- | --- | --- | --- |
| 0–3 | The ticket | "My estimation never arrived." | Saga diagram |
| 3–10 | Foundations | Three signals; `ILogger`, `Activity`, `Meter`; setup; OTLP and collector; Aspire in one sentence | `Extensions.cs`, one diagram |
| 10–20 | 1. One case, one trace | Propagation through Rebus; broken at callbacks; signed `traceparent` in the URL; parent vs link; `peer.service` | `CallbackTracing.cs`, `CallbackSigner.cs`, `PeerService.cs`, one healthy case trace |
| 20–30 | 2. Metrics you can trust | Business metrics; bounded cardinality; invisible first increment; double counts on retries; lost exemplar; testing telemetry | `CustomerLabels.cs`, `EstimationMetrics.cs`, `RecordWhenHandled`, `EstimationMetricsTests`, `CallbackTracingTests` |
| 30–38 | 3. Close the ticket | `lost-callbacks`: wait timeouts, time per state, calls vs callbacks, one case's trace and logs | Grafana: Overview, Case flow, Edges, Alert rules |
| 38–40 | Wrap-up | Answer the ticket; three things to do on Monday | |
| 40–45 | Questions | Backup slides: sampling long traces, filtered on-call Grafana | `observability.md` |

Each stop follows the same shape: the problem, the obvious answer and why it fails, what the sample does, the proof, and one best practice to take away *(proposed)*.

Logs have no block: customer scopes appear in stop 2 and one case's logs in stop 3.

## Demos and timing

- Start the traffic generator at least 10 minutes before the talk.
- Switch `external-imageprocess` to `lost-callbacks` at the end of stop 1 (about minute 19), so there is data by minute 30.
- Stop 3 relies on the **Wait timeouts** alert. **Case failure rate** needs more than 20% failures over 15 minutes, held for 5, and only cases that lose every image fail, so it is mentioned only if it happens to fire.
- Each stop has a screenshot to fall back on *(proposed)*. The blueprint lists them; taking them is the speaker's job.

## Deliverable and constraints

- A new blueprint, `docs/talks/M5-one-ticket-three-problems.md`, plus its entry in `docs/talks/README.md` as a mid-level, big-picture talk. I1 stays as the 60-minute introductory version, so the references other outlines make to its sections keep working *(proposed)*.
- In English, in the style of I1, using "customer" throughout.
- Same sections as I1: story, timed blocks with message, key points and files to show, demo steps, preparation checklist, files to open.
- Every claim about the sample is checked against the code or its docs.
- Slides are not part of this work.

## Left to the writer

Wording, slide suggestions, line references, and the exact three Monday actions.
