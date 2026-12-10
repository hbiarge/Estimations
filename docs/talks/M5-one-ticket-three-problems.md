# M5 · One ticket, three problems: observability in .NET

Talk blueprint. Observability for developers who already know the basics, with .NET, OpenTelemetry, Aspire and Grafana, using the Estimations sample.

- **Audience:** developers who already use logs, metrics or traces and want to go further.
- **Length:** 45 minutes: 40 of talk and demos, 5 of questions.
- **One idea to take home:** in a distributed system, the telemetry you get for free stops at the interesting places; the work is repairing it and being able to trust it.

## The story

Open with a support ticket: *"A customer says their estimation never arrived. Ticket `3f2a…`."*

One request becomes a saga with seven services, RabbitMQ, PostgreSQL, timeouts, retries and external systems that answer later through callbacks ([messages-flow.md](../messages-flow.md)). No single log file or stack trace answers the ticket. After a quick recap of the basics, each of three stops solves one problem that stands between you and the answer, and the last one closes the ticket live.

## Timetable

| Time | Block | Question it answers |
| --- | --- | --- |
| 0–3 | The ticket | Why is this hard? |
| 3–10 | Foundations, fast | What do .NET and OpenTelemetry give us? |
| 10–20 | Stop 1 · One case, one trace | What happened to this request? |
| 20–30 | Stop 2 · Metrics you can trust | How often, and for whom? Can I believe the number? |
| 30–38 | Stop 3 · Close the ticket | Where did it get stuck, and why? |
| 38–40 | Wrap-up | What do I do on Monday? |
| 40–45 | Questions | |

---

## The ticket (0–3)

**Message:** you own the code in production, and the question that arrives is about one customer's one request.

- Read the ticket out loud. Ask the room where they would look first.
- Show the diagram in [messages-flow.md](../messages-flow.md). Every case belongs to a customer (`acme`, `globex` or `initech`), which adds a second question: *who else is affected?*
- Promise: by minute 38 we know what happened, to whom, and whose fault it is.

---

## Foundations, fast (3–10)

**Message:** .NET already has the instrumentation APIs. OpenTelemetry collects and ships what they produce.

This is a recap. Don't teach it from zero.

| Signal | Good at | .NET API (in the BCL) |
| --- | --- | --- |
| Metrics | How much, how often, how fast, for the whole system. Cheap; what you alert on | `Meter`, `IMeterFactory` |
| Traces | The path and timing of one request across services | `ActivitySource`, `Activity` |
| Logs | The detail of one moment, with context | `ILogger` |

**Show:** [Extensions.cs:40-93](../../src/Aspire/Acheve.ServiceDefaults/Extensions.cs), the setup of every service.

- Logs, metrics and traces in one method; ASP.NET Core, `HttpClient`, the runtime and Rebus come instrumented.
- **The silent failure:** without `AddMeter("Acheve.Estimations")` or `AddSource(...)`, your own instrumentation records nothing and nothing complains. `StartActivity` returns `null` when nobody listens, hence all the `activity?.`.
- `UseOtlpExporter()` only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set ([Extensions.cs:95-106](../../src/Aspire/Acheve.ServiceDefaults/Extensions.cs)): the code doesn't know where telemetry goes.

**OTLP and the collector**, one slide. [otel-collector.yaml](../../src/Aspire/Acheve.AppHost/otel-collector.yaml) decides who receives what, including what we didn't write: it scrapes RabbitMQ and Keycloak, and Keycloak sends its traces too.

```mermaid
flowchart LR
    S[".NET services<br/>ILogger · Activity · Meter"] -- OTLP --> C[OTel Collector]
    R[RabbitMQ /metrics] -- scrape --> C
    K[Keycloak] -- "scrape /metrics · OTLP traces" --> C
    C -- OTLP --> D[Aspire dashboard]
    C -- OTLP --> G["Grafana LGTM<br/>Tempo · Loki · Prometheus"]
    C -- "OTLP (filtered)" --> O["On-call Grafana"]
    X["External systems<br/>(own AppHost + collector)"] -- OTLP --> G
```

**Aspire**, one sentence: it starts the whole system with telemetry on, and its dashboard is the inner-loop view; Grafana keeps history and alerts.

**If you're late, cut:** the diagram's on-call and external boxes. Be at stop 1 by minute 10.

---

## Stop 1 · One case, one trace (10–20)

**The problem.** The ticket is about one request that crosses HTTP, gRPC, RabbitMQ and systems we don't own, over seconds or minutes.

**The obvious answer, and why it fails.** "Distributed tracing is automatic." It is, up to our border: `traceparent` travels over HTTP and gRPC, and Rebus copies it into message headers, including the deferred timeouts stored in PostgreSQL. The external systems call back later **without** our context, so each callback would start an orphan trace.

**What the sample does.**

- It puts the current `traceparent` **in the callback URL** it hands to the external system ([AnalyseImageHandler.cs:31](../../src/Application/Acheve.Application.ExternalImageProcessor/Handlers/AnalyseImageHandler.cs)).
- It signs it with the rest of the URL, so nobody can attach a callback to someone else's trace ([CallbackSigner.cs:69-89](../../src/Common/Acheve.Common.Shared/CallbackSigner.cs)).
- When the callback arrives and the signature is good ([ImageAnalysisCallbackEndpoints.cs:36-48](../../src/Application/Acheve.Application.Api/Features/ImageAnalysisCallback/ImageAnalysisCallbackEndpoints.cs)), it starts a span whose **parent** is the original span, with a **link** to the incoming request's own span ([CallbackTracing.cs:32-53](../../src/Common/Acheve.Common.Shared/CallbackTracing.cs)). Parent means "part of this operation"; link means "related to that one".
- It names the other side: Tempo can't pair our call with a span from a system that doesn't join our traces, so outgoing calls are tagged with `peer.service` ([PeerService.cs:15-25](../../src/Aspire/Acheve.ServiceDefaults/PeerService.cs)) and the service graph still draws the edge to each one by name.

**Show (demo, 3 min).**

1. **First thing in stop 1, about minute 10,** send the POST of [requests.http](../../requests.http) and copy the returned ticket; then explain. When you reach the demo, open **Traces** in the application's Aspire dashboard (https://localhost:17000) and find your case by filtering on the attribute `estimation.case_number` = your ticket. The traffic generator fills the list, so don't scroll for it.
2. Follow it: Api → ProcessManager → the workers → the wait for the external system → the `image analysis callback` span joining the same trace → its logs. The external systems' own spans aren't here, as with real systems you don't own.
3. Point at the link on the callback span.
4. **Last action, about minute 19:** in the **external** AppHost's dashboard (https://localhost:17100), on `external-imageprocess`, run **Commands → Chaos: lost-callbacks**. Don't explain it yet; say "we'll come back to this".

**Take away:** find where your trace breaks, and carry the context across it yourself.

**If you're late, cut:** `peer.service`. Never cut the chaos switch.

**Fallback:** screenshot of one full case trace with the callback span selected.

---

## Stop 2 · Metrics you can trust (20–30)

**The problem.** The ticket is one case. Is it one, or one in four? Is it one customer, or all of them?

**The obvious answer, and why it fails.** "Add a counter." A counter can be too expensive, miss its first increment, count twice, or lose its link to a trace, and none of these throws an exception.

**What the sample does.**

1. **Counts the business.** Cases started and finished by result, final state, failure reason and customer; durations with buckets that fit a process of seconds to minutes ([EstimationMetrics.cs:13](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationMetrics.cs)).
2. **Bounds the labels.** A label value is a time series. [CustomerLabels.cs](../../src/Common/Acheve.Common.Shared/CustomerLabels.cs) keeps the name of the known customers and records every other one as `other`. Spans and logs take any number: [CustomerTelemetry.cs:15-25](../../src/Common/Acheve.Common.Shared/CustomerTelemetry.cs) puts the customer on the current span and, through a logging scope, on every log inside it.
3. **Starts counters at zero.** Prometheus can't see the first increment of a series that appears with value 1, so rare failures are undercounted ([`StartCountersAtZero`, EstimationMetrics.cs:52-78](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationMetrics.cs)).
4. **Doesn't count retries.** [`RecordWhenHandled`, EstimationSaga.cs:185-213](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationSaga.cs) records only once Rebus acks the message (`OnAck`).
5. **Keeps the exemplar.** The fix above has its own bug: `OnAck` runs after the message's span has ended, so histograms would have no current trace. The same method records inside a carrier `Activity` with the same trace id, so a point on a latency panel still opens its trace in Tempo.
6. **Tests the telemetry.** `MetricCollector` for metrics, `ActivityListener` for spans.

| Test | What it protects |
| --- | --- |
| `A_thousand_distinct_customers_add_no_series_beyond_known_plus_other` | The cardinality budget |
| `Every_known_counter_series_starts_at_zero` | The invisible first increment |
| `Handler_that_fails_and_is_retried_counts_the_case_once` | Double counts on retries |
| `Callback_span_links_to_the_incoming_request_span` | The repair of stop 1 |

**Show.** Code and tests only, no live demo: [EstimationMetricsTests.cs](../../test/Application/Acheve.Application.ProcessManager.Tests/Handlers/EstimationMetricsTests.cs) and [CallbackTracingTests.cs](../../test/Application/Acheve.Application.ProcessManager.Tests/Handlers/CallbackTracingTests.cs). Open the retry test and read it.

**Take away:** telemetry is code. It has bugs, so test it.

**If you're late, cut:** the exemplar carrier (point 5). Start stop 3 at minute 30.

**Fallback:** none needed; everything is in the IDE.

---

## Stop 3 · Close the ticket (30–38)

**The problem.** Something has been failing since minute 19, and now we answer the ticket.

**The obvious answer, and why it fails.** "Look for errors." Every HTTP call to the external system succeeded. Retries have nothing to retry, and nothing throws. Only the saga's own waits notice that an answer never came.

**What the sample does.** It measures what is *not* happening: a wait that runs out is recorded as a result, and the age of the oldest running case is a gauge ([StateMetrics.cs:24-28](../../src/Application/Acheve.Application.StateHolder/StateMetrics.cs)), the best single signal that something is stuck.

**Show (demo, in Grafana).**

1. **Overview**: **p95 duration** is up, **Oldest running** and **Cases running per state** have grown, **Success rate** is down. It moves less than the duration: a case fails (`no_valid_images`) only when all its images are lost. Switch the **Customer** variable: it isn't just one customer. If **Case duration** shows exemplar dots, click one to open a slow case's trace; if it doesn't, move on.
2. **Case flow**: in **Time spent in each state (p95)**, `WaitingForImagesToBeAnalysed` jumps; **Wait timeouts** climbs on the image-analysis line. *Where* is answered.
3. **Edges and dependencies**, `external-imageprocess` section: our calls are accepted, **Our calls vs callbacks** opens a gap and **Callbacks never received** rises. *Us or them?* Them.
4. **One case**: with **Customer** set to all, find a "Wait time exceeded to get the analysis of image" line in **Warnings and errors for customer $customer** on Case flow, and copy its case number into **Case number** (the logs panel stays empty until you do). A case fails only when every one of its images timed out or failed: if its logs show an image that was analysed, pick another. The logs show the request, the waits and the timeout. Then open the trace: **Explore > Tempo**, TraceQL `{ span.estimation.case_number = "<ticket>" }` (the **Recent cases** table doesn't filter by case number). It shows the analysis request and no callback. *The ticket is answered.*
5. **Alerting > Alert rules**: **Wait timeouts** is firing. If **Case failure rate** is firing too, show its instance per customer; don't wait for it.
6. Switch `external-imageprocess` back to **Chaos: healthy** in the external AppHost's dashboard.

**Take away:** alert on the symptom you can't get from an error: work that doesn't finish.

**If you're late, cut:** the Alert rules visit (step 5). Keep step 6.

**Fallback:** one screenshot per step 1 to 5, or a recording of the whole demo.

---

## Wrap-up (38–40)

Answer the ticket in one slide:

- **Metrics** said that it was happening, since when, and to whom.
- **The trace** said which hop never answered.
- **The logs** of that case said what the saga did about it.

Three things to do on Monday:

1. Find one place where your trace breaks and carry the context across it.
2. Add one business metric, bound its labels and write a test for it.
3. Break one dependency on purpose and see whether your telemetry says which.

---

## Questions (40–45): backup slides

- **"Do you keep every trace?"** Here, yes. A case can last about 11 minutes, so tail sampling in the collector would decide before the interesting end. See [Sampling and long traces](../observability.md#sampling-and-long-traces), and talk [E1](E1-sampling-traces-that-last-11-minutes.md).
- **"Does everyone see all of this?"** No: a second Grafana gets a filtered copy, decided in the collector. See [On-call Grafana](../observability.md#on-call-grafana).

---

## Preparation checklist

The day before:

- [ ] `dotnet dev-certs https --trust`, Docker running.
- [ ] Rehearse the whole talk once. Note how many minutes after the `lost-callbacks` switch **Wait timeouts** starts firing, and whether **Case failure rate** fires at all by minute 30.
- [ ] Take the fallback screenshots of stops 1 and 3. The `lgtm-data` volume keeps telemetry between runs, so the rehearsal also leaves history.
- [ ] Check that `dotnet test --project test/Application/Acheve.Application.ProcessManager.Tests` passes.

Before going on stage:

- [ ] Start `Acheve.External.AppHost`, then `Acheve.AppHost`, in two terminals. The [README](../../README.md) has the commands.
- [ ] Set every chaos scenario to `healthy` (the rehearsal leaves them as you left them if the AppHosts keep running) and stop any chaos monkey strategy.
- [ ] Press **Start** on `trafficgenerator` at least 10 minutes before, so the dashboards have a healthy history.
- [ ] Log in to Grafana once (`admin`/`admin`).
- [ ] Run the token request of [requests.http](../../requests.http) and keep the file ready for stop 1.
- [ ] Open tabs: both Aspire dashboards (ports 17000 and 17100), Grafana **Overview**, **Case flow**, **Edges and dependencies**, **Alert rules**.
- [ ] Bump the IDE and browser zoom.

## Files to have open in the IDE

| Block | Files |
| --- | --- |
| Foundations | [Extensions.cs](../../src/Aspire/Acheve.ServiceDefaults/Extensions.cs), [otel-collector.yaml](../../src/Aspire/Acheve.AppHost/otel-collector.yaml) |
| Stop 1 | [AnalyseImageHandler.cs](../../src/Application/Acheve.Application.ExternalImageProcessor/Handlers/AnalyseImageHandler.cs), [CallbackSigner.cs](../../src/Common/Acheve.Common.Shared/CallbackSigner.cs), [ImageAnalysisCallbackEndpoints.cs](../../src/Application/Acheve.Application.Api/Features/ImageAnalysisCallback/ImageAnalysisCallbackEndpoints.cs), [CallbackTracing.cs](../../src/Common/Acheve.Common.Shared/CallbackTracing.cs), [PeerService.cs](../../src/Aspire/Acheve.ServiceDefaults/PeerService.cs), [requests.http](../../requests.http) |
| Stop 2 | [EstimationMetrics.cs](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationMetrics.cs), [EstimationSaga.cs](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationSaga.cs), [CustomerLabels.cs](../../src/Common/Acheve.Common.Shared/CustomerLabels.cs), [CustomerTelemetry.cs](../../src/Common/Acheve.Common.Shared/CustomerTelemetry.cs), [EstimationMetricsTests.cs](../../test/Application/Acheve.Application.ProcessManager.Tests/Handlers/EstimationMetricsTests.cs), [CallbackTracingTests.cs](../../test/Application/Acheve.Application.ProcessManager.Tests/Handlers/CallbackTracingTests.cs) |
| Stop 3 | [StateMetrics.cs](../../src/Application/Acheve.Application.StateHolder/StateMetrics.cs) |

## Related

A 45-minute, mid-level take on [I1](I1-do-you-know-what-your-system-is-doing.md). Stop 1 expands in [M1](M1-tracing-across-a-bus-and-systems-you-dont-own.md), stop 2 in [M2](M2-business-metrics-in-dotnet.md) and [E2](E2-when-your-telemetry-lies.md).
