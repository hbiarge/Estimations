# I1 · Do you know what your system is doing?

Talk blueprint. Observability for developers, with .NET, OpenTelemetry, Aspire and Grafana, using the Estimations sample.

- **Audience:** developers who write and ship services. Not SREs.
- **Length:** 45 minutes: 40 of talk and demos, 5 of questions.
- **One idea to take home:** observability is how you, the developer, ask your running system questions you didn't plan for, and get answers without shipping new code.

## The story that runs through the talk

Open with a support ticket: *"A customer says their estimation never arrived. Ticket `3f2a…`."*

The system is a good villain for that story: one request becomes a saga with seven services, RabbitMQ, PostgreSQL, timeouts, retries and external systems that answer through callbacks, one of them per customer ([messages-flow.md](../messages-flow.md)). No single log file, no single stack trace, no debugger to attach. Every section of the talk gives you one more tool to answer the ticket, and the final demo closes it.

Every case belongs to a customer (three of them play against the system: `acme`, `globex` and `initech`, each with its own Keycloak client). That adds a second question to the ticket: *who else is affected?* It also gives the talk its best example of the metrics-versus-logs-versus-traces trade-off (section 5).

## Timetable

| Time | Block | Question it answers |
| --- | --- | --- |
| 0–4 | 1. Why should a developer care? | Why is this hard? |
| 4–7 | 2. Instrumentation in .NET | What does .NET give us? |
| 7–9 | 3. OpenTelemetry and OTLP | Where does the telemetry go? |
| 9–10 | 4. Aspire | What do I get from F5? |
| 10–18 | 5. Metrics | How often, how fast, for whom, and can I believe it? |
| 18–20 | 6. Logs | What happened at that moment? |
| 20–29 | 7. Distributed traces, with demo 1 | What happened to this request? |
| 29–38 | 8. Grafana, with demo 2 | Where did it get stuck, and why? |
| 38–40 | 9. Wrap-up | What do I do on Monday? |
| 40–45 | Questions | |

If you're late, cut in this order: the exemplar carrier (section 5), the alert routing in demo 2 (step 7, but still switch back to `healthy`), and the on-call Grafana sentence (section 3). Start demo 2 by minute 32.

---

## 1. Why should a developer care? (0–4)

**Message:** you own the code in production, so you need to see what it does there. Monitoring tells you *that* something is wrong; observability helps you find out *why*, including for failures nobody predicted.

Key points:

- Distributed systems fail in partial, slow, weird ways: one external system is flaky, a callback never comes, a queue fills up.
- Logs alone answer "what did this process say?". They don't answer "what happened to this request across five processes?".
- The three signals and what each is good at:
  - **Metrics:** how much, how often, how fast. Cheap, aggregated, good for dashboards and alerts.
  - **Traces:** the path and timing of one request across services.
  - **Logs:** the detail of a single moment, with context.
- The value is in **connecting them**: from a metric spike, to the traces behind it, to the logs of one of them. Here the first jump is a click: the latency panels carry **exemplars**, points that open the trace of one slow case in Tempo.

---

## 2. Instrumentation in .NET (4–7)

**Message:** .NET already has the instrumentation APIs built in. You don't depend on a vendor in your code; you use BCL types and plug OpenTelemetry in at startup.

| Signal | .NET API (in the BCL) | OpenTelemetry name |
| --- | --- | --- |
| Logs | `ILogger` (Microsoft.Extensions.Logging) | LogRecord |
| Traces | `ActivitySource` / `Activity` (System.Diagnostics) | Tracer / Span |
| Metrics | `Meter` / `IMeterFactory` (System.Diagnostics.Metrics) | Meter / Instrument |

Key points:

- ASP.NET Core, `HttpClient`, gRPC and the runtime already emit traces and metrics with these APIs. Libraries can too: Rebus does (`AddRebusInstrumentation`).
- Nothing is recorded unless someone listens: a `StartActivity` with no listener returns `null` (show the `activity?.` null-conditional calls).
- **Auto-instrumentation gets you 80%. The last 20% is your domain**, and only you can write it.

**Show:** [Extensions.cs:40-96](../../src/Aspire/Acheve.ServiceDefaults/Extensions.cs) — the whole setup for every service in ~50 lines:

- `builder.Logging.AddOpenTelemetry(...)` — logs.
- `.WithMetrics(...)` — ASP.NET Core, HttpClient, runtime, Rebus, plus our own meters by name (`AddMeter("Acheve.Estimations")`).
- `.WithTracing(...)` — our `ActivitySource` (named after the app), the gRPC client, ASP.NET Core, HttpClient, Rebus.
- `AddSource("Grpc.Net.Client")` (lines 81-83) is the same lesson from a library: without it the gRPC client's span is not recorded, so the HTTP request of the Api's state query has no parent and hangs apart from the rest of its trace.
- The filter that drops `/health` and `/alive` from traces (lines 84-88): a first "noise" best practice.
- `UseOtlpExporter()` only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (lines 98-109): the code doesn't know where telemetry goes.

**Talking point:** "If you forget `AddMeter("YourMeter")` or `AddSource("YourSource")`, your instrumentation silently records nothing." Point at the comments in [Constants.cs:40-59](../../src/Common/Acheve.Common.Shared/Constants.cs) that tie each meter name to its registration.

---

## 3. OpenTelemetry and OTLP (7–9)

**Message:** OpenTelemetry is the open standard for producing and shipping telemetry. Instrument once, send it anywhere.

Key points, all over the pipeline diagram:

- In .NET the BCL plays the API role; the OpenTelemetry SDK collects, batches and exports over **OTLP**, which every serious backend speaks.
- **The Collector** sits between apps and backends. It also scrapes what you didn't write (RabbitMQ, Keycloak) and sends a filtered copy to an on-call Grafana (talk [E5](E5-an-agent-on-call.md), one sentence).
- Changing backend, or what each backend gets, is a config change ([otel-collector.yaml](../../src/Aspire/Acheve.AppHost/otel-collector.yaml)), not a code change.

**Diagram for the slide:**

```mermaid
flowchart LR
    S[".NET services<br/>ILogger · Activity · Meter"] -- OTLP --> C[OTel Collector]
    R[RabbitMQ /metrics] -- scrape --> C
    K[Keycloak] -- "scrape /metrics · OTLP traces" --> C
    C -- OTLP --> D[Aspire dashboard]
    C -- OTLP --> G["Grafana LGTM<br/>Tempo · Loki · Prometheus"]
    C -- "OTLP (filtered)" --> O["On-call Grafana<br/>lgtm-oncall"]
    X["External systems<br/>(own AppHost + collector)"] -- OTLP :14317 --> G
```

---

## 4. Aspire: observability from F5 (9–10)

**Message:** Aspire makes "telemetry on by default" the path of least resistance in local development.

Key points:

- **ServiceDefaults**: one `AddServiceDefaults()` call per service gives logs, traces, metrics, health checks and service discovery.
- **AppHost**: the system in C#. It injects `OTEL_EXPORTER_OTLP_ENDPOINT` and friends into each process, so the services need no telemetry config.
- **Dashboard**: an OTLP backend in memory. Great for the inner loop, not for production.

---

## 5. Metrics (10–18)

**Message:** metrics are numbers you can aggregate. They answer "how much, how often, how fast" for the whole system, cheaply, and they are what you alert on.

Key points:

- **Instrument types:** counter (only goes up), histogram (distribution: p50/p95/p99), gauge (a current value), up-down counter.
- **Technical metrics come for free** (HTTP duration, GC, thread pool, Rebus messages). **Business metrics are your job** and usually the most useful: "cases finished, by result" beats "CPU%".
- **Labels (tags) give dimensions, and cardinality costs.** `estimation.result` has 2 values; a case number as a label would create a time series per case. IDs go in traces and logs, never in metric labels.
- **The customer is the in-between case** (see below): useful on a metric, but only if the set is bounded.
- **Averages lie; use histograms and percentiles.** Choose buckets that fit your domain.

**Show:** [EstimationMetrics.cs](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationMetrics.cs)

- `IMeterFactory` + named meter; counters and histograms with units and descriptions (lines 26-50).
- Custom histogram buckets for a process that takes 25 s to several minutes (line 13, lines 38-44).
- Low-cardinality tag values as constants (`FailureReasons`, `ImageResults`, lines 137-162).
- A small trick for readable charts: the state and image metrics also carry `estimation.order` (10, 20, 30...). It sorts before the name as a Prometheus label, so legends follow the pipeline, not the alphabet, and it adds no series.
- **Subtle one:** `StartCountersAtZero()` (lines 52-78), now one series per known customer and one for `other`. Prometheus can't see the first increment of a series that appears with value 1, so rare failures would be undercounted. Great "this is why you test your metrics" story.
- **Same trap, metrics you don't own:** ASP.NET Core only creates an HTTP series on the first request with that route and status code, so the first rejected callback or the first 5xx reads as 0 with `increase()`. You can't pre-create those series, so the fix moves to the query: the **Rejected callbacks** and **Api 5xx ratio** rules add the whole value of series that are new in the window ([alerting.yaml:12-15](../../src/Aspire/Acheve.AppHost/grafana/provisioning/alerting.yaml), and the rules at lines 144 and 220).

**Show: the customer label** — [CustomerLabels.cs](../../src/Common/Acheve.Common.Shared/CustomerLabels.cs). "Which customer?" is a business question worth a dimension, but customers are not a fixed set. `CustomerLabels.For` keeps the name of the customers in `Customers:Known` and records every other one as `other`, so a thousand new customers add no series. The same id is free elsewhere ([CustomerTelemetry.cs](../../src/Common/Acheve.Common.Shared/CustomerTelemetry.cs)):

| Signal | Customers allowed | Why |
| --- | --- | --- |
| Metrics | the known ones + `other` | a label value is a time series |
| Traces | any number | an attribute on a span costs nothing per value |
| Logs | any number | Loki structured metadata, not an index label |

The case duration histogram gets only `result` and `customer` (a histogram multiplies series by its buckets), and the image and state metrics have no customer at all. **Choosing what goes where is the design work.**

**Show:** [EstimationSaga.cs `RecordWhenHandled`](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationSaga.cs) (line 187) — metrics are recorded only once Rebus acks the message (`OnAck`). A handler that fails and retries doesn't count twice. **Correctness of telemetry is part of correctness.** The same method has a second lesson, if there is time: `OnAck` runs after the message's span has ended, so the histograms would have no current trace and no **exemplar**. The code records inside a small carrier `Activity` with the same trace id, and the latency panels now link each point to its trace in Tempo. Metrics to traces in one click.

**Test it:** [EstimationMetricsTests.cs](../../test/Application/Acheve.Application.ProcessManager.Tests/Handlers/EstimationMetricsTests.cs). Wrong metrics are worse than no metrics, and none of these bugs throws an exception.

---

## 6. Logs (18–20)

**Message:** logs are for detail and context. Make them structured so you can query them, and correlate them with traces so you can find them.

Key points:

- **Structured logging:** message templates with named holes, not string interpolation. `"Case number {caseNumber}"` stores `caseNumber` as a field you can filter on in Loki.
- **Source-generated logging** (`[LoggerMessage]`) — faster, no boxing, the template is checked at compile time.
- **Automatic correlation:** every log written inside an `Activity` carries its `TraceId` and `SpanId`. You get "logs for this trace" for free.
- **Scopes add context once.** `CustomerTelemetry.BeginScope` puts `estimation.customer_id` on the current span and on every log written inside the scope, so no log call mentions it.
- **Levels mean something:** Warning = unexpected but handled (rejected callback, chaos injected); Error = needs a human. Noisy logs hide the important ones and cost money.

In Grafana the same fields are queries: `| estimation_customer_id="acme"` in Loki, `{ span.estimation.customer_id = "acme" }` in Tempo.

---

## 7. Distributed traces (20–29): the heart of the talk

**Message:** a trace is the story of one request across every service. Context propagation is what makes it one story instead of many.

Key points:

- **Trace, span, parent, attributes, events, status.** A span = one operation with a start, a duration and a parent.
- **W3C Trace Context** (`traceparent` header) carries the trace ID across HTTP and gRPC. Rebus carries it across RabbitMQ in message headers, so the trace follows the saga through the queue.
- **Async messaging still works:** one case is one trace even though no request waits for the result.
- **Where propagation breaks:** systems you don't own. The external systems call back later and don't send our `traceparent`, so each callback would start a new, orphan trace.

**Show (the best "real world" code in the repo):** [CallbackTracing.cs](../../src/Common/Acheve.Common.Shared/CallbackTracing.cs) and [CallbackSigner](../../src/Common/Acheve.Common.Shared/CallbackSigner.cs)

- We put the current `traceparent` **in the callback URL** we hand to the external system (and sign it, so nobody can forge it).
- When the callback arrives, `StartCallbackActivity` starts a span whose **parent** is the original span, with a **link** to the incoming request's own span (lines 32-53).
- Result: the case's trace continues across a system we don't control. Talk about parents vs links: a parent says "part of this operation", a link says "related to that one".

**Demo 1 (4 min):** in the application's Aspire dashboard (https://localhost:17000), with both AppHosts already running, send the POST to `/estimations` from [requests.http](../../requests.http) (its first request gets a token from Keycloak as `acme`). Open that case's trace, filtering on the attribute `estimation.case_number`: Api → ProcessManager → ImageDownloads → ExternalImageProcessor → (callback) → EstimationProcessor → (callback) → CallbackNotifier. Show the gap where the saga waits for a callback, the callback span joining back in, and the logs attached to each span. Point out that nobody wrote tracing code for the HTTP → RabbitMQ → saga path.

---

## 8. Grafana as an observability stack (29–38)

**Message:** the Aspire dashboard is for the inner loop. For history, dashboards, alerts and correlation across signals you need a real backend. Grafana LGTM is one example; the OTLP data is the same.

Key points:

- **L**oki (logs), **G**rafana (UI), **T**empo (traces), **M**imir/Prometheus (metrics). `grafana/otel-lgtm` packs them in one container for development.
- Tempo **derives** metrics from traces: service graph and span metrics (RED per endpoint and handler) without writing a single metric.
- Dashboards should answer a question each ([observability.md](../observability.md)). Don't tour them; demo 2 walks through **Overview**, **Case flow** and **Edges and dependencies**.
- **Alerts on symptoms, not causes:** case failure rate, slow cases (p95), stuck case, error-queue depth, and a customer who was never told (`Customer notification failing`). Users feel symptoms; causes are what you investigate after. Each rule links to the dashboard panel that explains it, and the **Overview** dashboard has a **Firing alerts** panel. 
- **Overview** and **Case flow** have a **Customer** variable, so "is it everyone or just one?" is a dropdown.
- **Case alerts are per customer:** one alert instance each, routed by the notification policy to that customer's internal on-call contact point (`oncall-acme`, ...), anything else to `oncall`. The contacts are emails that can't be delivered without SMTP, so show **Alerting > Notification policies** and the routing preview instead.
- Dashboards and alerts live in the repo ([grafana/](../../src/Aspire/Acheve.AppHost/grafana)) and are reviewed like code.

**Demo 2 — close the ticket (6 min).** Before the talk: start the traffic generator. Its rate follows a 10-minute wave (50% to 150% of 20 cases per minute), so **Cases started** rises and falls on a healthy system; say so before someone asks. During the demo:

1. **Overview** dashboard: all green. Success rate ~100%. Point at **Oldest running**: the age of the oldest case is the best single signal that something is stuck.
2. In the **external** AppHost's dashboard (https://localhost:17100), on `external-imageprocess`, run **Commands → Chaos: lost-callbacks**. Or let the `chaosmonkey` do it, from the application's dashboard.
3. Wait ~1-2 minutes. **Overview**: success rate drops, case duration rises (the **Customer** variable shows all three customers hit; click an exemplar on the duration panel to open one slow case's trace). (The **Chaos run** dashboard marks the scenario change on its charts.)
4. **Case flow**: time in `WaitingForImagesToBeAnalysed` jumps; the **Wait timeouts** panel's image-analysis line climbs (it now also has an image-download line, so say which one moves). *Where* is answered.
5. **Edges and dependencies**, `external-imageprocess` section: our calls are accepted, but in **Our calls vs callbacks** the callbacks line drops below the calls line and **Callbacks never received** climbs. *Us or them?* Them.
6. Pick a failed case: paste its ticket in **Case number** on Case flow, and its logs in Loki show the request, the waits and the timeout (the logs panel stays empty until you type a case number). Then open its trace in **Explore > Tempo** with `{ span.estimation.case_number = "<ticket>" }`: the analysis request and no callback. *The ticket from the opening slide is answered.*
7. **Alerting**: show **Wait timeouts** firing, and **Case failure rate** with one instance per customer; **Notification policies** shows each going to its own contact point. Switch the scenario back to **Chaos: healthy** and watch it recover.

Alternatives if you want a different story: `down` on `external-imageprocess` (External system failing + Case failure rate), or stop the CallbackNotifier from the Aspire dashboard (Queue backlog, Service down, then Stuck case). See [runtime-faults.md](../runtime-faults.md).

---

## 9. Wrap-up (38–40)

- Go back to the opening ticket: metrics told us *that*, *where* and *for whom*, traces told us *which hop*, logs told us *why*.
- Three things to do on Monday:
  1. Add `AddServiceDefaults()` (or the equivalent OpenTelemetry setup) and look at a trace of your own system.
  2. Add one business metric and one business ID to your logs and spans, and decide which dimensions may go on the metric.
  3. Write down the five questions you'd ask during an incident, and check you can answer them today.
- If there's time or interest: the same telemetry, read by an AI agent through a Viewer-only Grafana, is talk [E5 · An agent on call](E5-an-agent-on-call.md).

---

## Demo preparation checklist

- [ ] `dotnet dev-certs https --trust`, Docker running.
- [ ] Start `Acheve.External.AppHost`, then `Acheve.AppHost` (two terminals). The README has the commands.
- [ ] Log in to Grafana once (`admin`/`admin`) so the demo doesn't hit the password prompt.
- [ ] Start the `trafficgenerator` 10+ minutes before the talk so the dashboards have history.
- [ ] Keycloak starts with the AppHost; run the token request of [requests.http](../../requests.http) (customer `acme`) and keep the file ready for demo 1. The traffic generator uses its own tokens for `acme`, `globex` and `initech`.
- [ ] Set every chaos scenario to `healthy` before going on stage, and make sure no chaos monkey strategy is running (or start the one you want).
- [ ] Port 3300 free for the on-call Grafana, or ignore it: the main telemetry flows even if it can't start.
- [ ] Pre-open tabs: both Aspire dashboards (ports 17000 and 17100), Grafana Overview, Case flow, Edges, Alert rules, and Explore with the Tempo data source.
- [ ] Backup: screenshots or a short recording of demo 2 in case the network or Docker misbehaves. The `lgtm-data` volume keeps telemetry between runs, so a rehearsal the day before also leaves history to show.
- [ ] Bump the IDE/terminal font size and the Grafana zoom.

## Files to have open in the IDE

| Section | File |
| --- | --- |
| 2. Instrumentation | [Extensions.cs](../../src/Aspire/Acheve.ServiceDefaults/Extensions.cs), [Constants.cs](../../src/Common/Acheve.Common.Shared/Constants.cs) |
| 5. Metrics | [EstimationMetrics.cs](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationMetrics.cs), [EstimationSaga.cs](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationSaga.cs), [CustomerLabels.cs](../../src/Common/Acheve.Common.Shared/CustomerLabels.cs), [EstimationMetricsTests.cs](../../test/Application/Acheve.Application.ProcessManager.Tests/Handlers/EstimationMetricsTests.cs) |
| 7. Traces | [CallbackTracing.cs](../../src/Common/Acheve.Common.Shared/CallbackTracing.cs), [CallbackSigner.cs](../../src/Common/Acheve.Common.Shared/CallbackSigner.cs), [requests.http](../../requests.http) |
| 8. Grafana | [grafana/dashboards](../../src/Aspire/Acheve.AppHost/grafana/dashboards), [grafana/provisioning/alerting.yaml](../../src/Aspire/Acheve.AppHost/grafana/provisioning/alerting.yaml) |
