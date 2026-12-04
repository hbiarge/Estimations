# 45-Minute Observability Talk Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Write the blueprint of a 45-minute, mid-level observability talk built on the Estimations sample, and list it in the talk index.

**Architecture:** One new Markdown file in `docs/talks/`, following the sections of I1, plus an edit to the talk index. I1 and the code don't change.

**Tech Stack:** Markdown, Mermaid. The sample: .NET, OpenTelemetry, Aspire, Rebus, Grafana LGTM.

**Spec:** [2026-12-04-observability-talk-45min-design.md](../specs/2026-12-04-observability-talk-45min-design.md)

## Global Constraints

- Timed blocks, exactly: 0–3 ticket, 3–10 foundations, 10–20 stop 1, 20–30 stop 2, 30–38 stop 3, 38–40 wrap-up, 40–45 questions.
- Audience: intermediate. Foundations are a recap and end at minute 10.
- In English, in the style of [I1](../../talks/I1-do-you-know-what-your-system-is-doing.md), saying "customer", never "client" for a customer.
- Every claim about the sample is checked against the code or its docs. Line references are read from the current files, not copied from I1.
- No changes to code, dashboards, alerts or I1. No slides.
- No commits unless the user asks.

## Review Focus

- **An alert that hasn't fired by minute 30:** Demo steps depend only on **Wait timeouts**; **Case failure rate** is "mention if firing". Stop 3 must still work from panels alone.
- **A scenario left on after a rehearsal:** the checklist sets every scenario to `healthy` and stops the chaos monkey before the talk.
- **An empty panel on stage:** the logs panel on **Case flow** stays empty until a ticket is pasted in **Case number**, and no exemplar may be on screen. Each demo step that uses either says what to do.
- **No history in Grafana:** the checklist starts the traffic generator at least 10 minutes before, and each stop names its fallback screenshot.
- **A stop that overruns:** each stop says what to cut first, so stop 3 still starts at minute 30.

---

### Task 1: The blueprint and its index entry

**Files:**
- Create: `docs/talks/M5-one-ticket-three-problems.md`
- Modify: `docs/talks/README.md` (table row "Big picture", column "Mid")
- Read: `docs/talks/I1-*.md`, `docs/talks/M1-*.md`, `docs/talks/M2-*.md`, `docs/talks/E2-*.md`, `docs/observability.md`, `docs/chaos-scenarios.md`, `docs/runtime-faults.md`, `docs/system.md` ("Timeouts and limits")

**Interfaces:**
- Title: `# M5 · One ticket, three problems: observability in .NET`
- Index cell: `[M5 · One ticket, three problems](M5-one-ticket-three-problems.md)`

- [ ] **Step 1: Write the header and the story**

Header bullets as in I1: Audience (developers who already use logs, metrics or traces and want to go further), Length (45 minutes, 40 of talk and demos, 5 of questions), one idea to take home: "In a distributed system the telemetry you get for free stops at the interesting places; the work is repairing and trusting it." Then the ticket story (*"A customer says their estimation never arrived. Ticket `3f2a…`."*), the link to `../messages-flow.md`, and the timetable.

- [ ] **Step 2: Write the ticket and foundations blocks**

Foundations: three signals in one table; `ILogger` / `Activity` + `ActivitySource` / `Meter` + `IMeterFactory`; show `Extensions.cs` (`ConfigureOpenTelemetry`, the `AddMeter` / `AddSource` silent failure, `UseOtlpExporter`); the collector diagram from I1 section 3; Aspire in one sentence.

- [ ] **Step 3: Write the three stops**

Each stop has these parts in this order: **The problem**, **The obvious answer, and why it fails**, **What the sample does**, **Show**, **Take away** (one practice), **If you're late, cut**.

| Stop | Must cover | Files and tests to show | Cut first |
| --- | --- | --- | --- |
| 1. One case, one trace | `traceparent` over HTTP, gRPC and Rebus (deferred timeouts too); orphan traces at callbacks; signed `traceparent` in the URL; parent vs link; `peer.service` | `CallbackTracing.cs`, `CallbackSigner.cs`, `PeerService.cs` | `peer.service` |
| 2. Metrics you can trust | business metrics; `CustomerLabels` (known + `other`); `StartCountersAtZero`; `RecordWhenHandled` / `OnAck`; the carrier activity that keeps exemplars; testing telemetry with `MetricCollector` and `ActivityListener` | `CustomerLabels.cs`, `CustomerTelemetry.cs`, `EstimationMetrics.cs`, `EstimationSaga.cs`; tests `Handler_that_fails_and_is_retried_counts_the_case_once`, `A_thousand_distinct_customers_add_no_series_beyond_known_plus_other`, `Every_known_counter_series_starts_at_zero`, `Callback_span_links_to_the_incoming_request_span` | the exemplar carrier |
| 3. Close the ticket | live investigation; "age of the oldest running case" (`StateMetrics.cs`); customer scopes giving logs for one case | Grafana only | the Alert rules visit |

- [ ] **Step 4: Write the demos**

- Stop 1 (2–3 min): one healthy case trace in the Aspire dashboard, sent with `requests.http`; point at the wait, the callback span and its link. Last action, about minute 19: switch `external-imageprocess` to `lost-callbacks` from its **Commands**.
- Stop 3, in order: **Overview** (success rate, duration, oldest case); **Case flow** (**Time spent in each state (p95)**, **Wait timeouts**); **Edges and dependencies** (**Our calls vs callbacks**, **Callbacks never received**); paste a failed ticket in **Case number** for its trace and logs; **Wait timeouts** alert; switch back to `healthy`.
- Check every panel and alert name against the dashboard JSON and `alerting.yaml`.
- State that only cases losing every image fail (`no_valid_images`), so the success rate moves less than the duration.

- [ ] **Step 5: Write the wrap-up, questions, checklist and file table**

Wrap-up: answer the ticket, then three Monday actions: (1) find one place where your trace breaks and carry the context across it; (2) add one business metric, bound its labels and write a test for it; (3) break one dependency on purpose and see whether your telemetry says which. Questions: backup slides on sampling long traces (`observability.md`) and the filtered on-call Grafana. Checklist: I1's, adjusted to cover every line of Review Focus, plus one rehearsal that times when **Wait timeouts** fires after the switch. Fallback screenshots listed per stop. File table per block.

- [ ] **Step 6: Add the index entry**

Put the index cell from **Interfaces** in the empty "Big picture / Mid" cell of `docs/talks/README.md`.

- [ ] **Step 7: Verify links**

Run from the worktree root:

```bash
cd docs/talks && grep -oE '\]\([^)#]+' M5-one-ticket-three-problems.md README.md | sed 's/.*](//' | grep -v '^http' | sort -u | while read -r f; do [ -e "$f" ] || echo "MISSING $f"; done
```

Expected: no output.

- [ ] **Step 8: Verify names and tests**

For each panel, alert, test and symbol the blueprint names, search for it in `src/` or `test/`; each must be found. Open each line reference and confirm it shows what the text says. Then:

```bash
dotnet test --project test/Application/Acheve.Application.ProcessManager.Tests
```

Expected: all tests pass.

- [ ] **Step 9: Check scope**

Run: `git status --short`
Expected: only `docs/talks/M5-one-ticket-three-problems.md` (new), `docs/talks/README.md` (modified) and `docs/superpowers/` (new).
