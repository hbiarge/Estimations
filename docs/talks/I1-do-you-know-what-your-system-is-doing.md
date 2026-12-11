# I1 · Do you know what your system is doing?

Talk blueprint. Observability for developers, with .NET, OpenTelemetry, Aspire and Grafana, using the Estimations sample.

- **Audience:** developers who write and ship services. Not SREs.
- **Length:** 60 minutes: 45 of talk and demos, 15 of questions.
- **One idea to take home:** observability is how you, the developer, ask your running system questions you didn't plan for, and get answers without shipping new code.

## The story that runs through the talk

Open with a support ticket: *"A customer says their estimation never arrived. Ticket `3f2a…`."*

The system is a good villain for that story: one request becomes a saga with seven services, RabbitMQ, PostgreSQL, timeouts, retries and external systems that answer through callbacks, one of them per customer ([messages-flow.md](../messages-flow.md)). No single log file, no single stack trace, no debugger to attach. Every section of the talk gives you one more tool to answer the ticket, and the final demo closes it.

Every case belongs to a customer (three of them play against the system: `acme`, `globex` and `initech`, each with its own Keycloak client). That adds a second question to the ticket: *who else is affected?* It also gives the talk its best example of the metrics-versus-logs-versus-traces trade-off (section 5).

## Timetable

| Time | Block | Question it answers |
| --- | --- | --- |
| 0–4 | 1. Why should a developer care? | Why is this hard? |
| 4–9 | 2. Instrumentation in .NET | What does .NET give us? |
| 9–13 | 3. OpenTelemetry and OTLP | Where does the telemetry go? |
| 13–18 | 4. Aspire, with demo 1 | What do I get from F5? |
| 18–24 | 5. Metrics | How often, how fast, and for whom? |
| 24–27 | 6. Logs | What happened at that moment? |
| 27–33 | 7. Distributed traces, with demo 2 | What happened to this request? |
| 33–42 | 8. Grafana, with demo 3 | Where did it get stuck, and why? |
| 42–44 | 9. Best practices | What should I copy? |
| 44–45 | 10. Wrap-up | What do I do on Monday? |
| 45–60 | Questions | |

The schedule is tight. If you're late, cut in this order: the on-call Grafana (sections 3 and 4), the exemplar carrier (section 5), `peer.service` (section 7), and the alert routing in demo 3 (step 7, but still switch back to `healthy`). Start demo 3 by minute 36.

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

**Slide: the questions observability answers** (each mapped to this system, use it as a promise of what the talk will show):

| Question a developer asks | In Estimations | Signal |
| --- | --- | --- |
| Is the system healthy right now? | Cases started, success rate, cases running | Metrics |
| Where is this one request, and why is it stuck? | Follow a case number across the saga | Traces + logs |
| Where does the time go? | Time spent in each case state | Metrics (histogram) + traces |
| Is it us or them? | Failures and latency per external system | Traces (service graph) + metrics |
| Are messages flowing or piling up? | Queue depth, error queue | Metrics (RabbitMQ) |
| What changed when it broke? | Chaos scenario switches marked on every chart | Metrics + logs |
| Who is affected? | Cases and failures per customer; one customer's logs and traces | Metrics + traces + logs |
| What did the customer actually see? | Traffic generator's view of each case | Metrics |

---

## 2. Instrumentation in .NET (4–9)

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

## 3. OpenTelemetry and OTLP (9–13)

**Message:** OpenTelemetry is the open standard for producing and shipping telemetry. Instrument once, send it anywhere.

Key points:

- **API vs SDK vs exporter.** In .NET the BCL plays the API role; the OpenTelemetry SDK collects, batches and exports.
- **OTLP** is the wire protocol (gRPC 4317, HTTP 4318). Every serious backend speaks it.
- **Resource attributes** describe *who* sent the data: `service.name`, `service.instance.id`, and here `service.namespace` to tell `application`, `external` and `tools` apart ([Extensions.cs:50-53](../../src/Aspire/Acheve.ServiceDefaults/Extensions.cs)).
- **Semantic conventions**: standard names (`http.request.method`, `http.response.status_code`, `peer.service`) so dashboards and tools work across languages and vendors. Prefix your own: `estimation.case_number`, `estimation.result`.
- **The Collector**: a pipeline between apps and backends — receive, process, export. Apps stay simple; routing, sampling and filtering live in one place.

**Show:** [otel-collector.yaml](../../src/Aspire/Acheve.AppHost/otel-collector.yaml)

- One OTLP receiver, two exporters: a copy to the Aspire dashboard, a copy to Grafana LGTM (pipelines at lines 120-140).
- Two more receivers that **scrape** the Prometheus endpoints of RabbitMQ (lines 15-30) and Keycloak (lines 31-42): telemetry from something you didn't write, in the same backend. Keycloak also sends traces over OTLP, with configuration only; the **Keycloak** dashboard shows both.
- A `filter` processor that drops the .NET SDK's own `dotnet-cli` telemetry (lines 48-58): the collector is where you remove noise without touching the code.
- A third, **filtered** copy for an on-call Grafana (lines 60-100 and the `*/oncall` pipelines, lines 141-163): only the `application` namespace, without the chaos metrics, logs and `chaos.injected` tag. Same apps, same SDK, a different view per backend, decided in YAML. One sentence and a pointer to talk [E5](E5-an-agent-on-call.md); see [observability.md](../observability.md#on-call-grafana).
- The point: changing backend, or what each backend gets, is a config change, not a code change.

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

## 4. Aspire: observability from F5 (13–18)

**Message:** Aspire makes "telemetry on by default" the path of least resistance in local development.

Key points:

- **ServiceDefaults**: one project every service references; one `AddServiceDefaults()` call gives logs, traces, metrics, health checks and service discovery. The services add what they depend on: `/health` fails while RabbitMQ (and, in the ProcessManager and StateHolder, PostgreSQL) can't be reached, and `/alive` doesn't include them.
- **AppHost**: describes the system in C#, now on Aspire 17 (`AddDotnetProject`), with the resources grouped by tags: Application, Tools, External and Infrastructure. Aspire injects `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_SERVICE_NAME` and friends into each process, so the services need no telemetry config. The same file starts Keycloak, so every request in the demo carries a real customer token.
- **Dashboard**: an OTLP backend in memory. Structured logs, traces and metrics with zero setup. Great for the inner loop, not for production (no persistence).
- It isn't a lock-in: the same OTLP data goes to any backend.

**Show:** [AppHost.cs](../../src/Aspire/Acheve.AppHost/AppHost.cs)

- `AddContainer("lgtm", "grafana/otel-lgtm", ...)` — a full observability stack in one container, with dashboards and alerts mounted from the repo (lines 50-69). **Dashboards as code.**
- A second LGTM, `lgtm-oncall`, with the same dashboards and alerts but only what a real team would see (lines 71-99). Skip it or give it one sentence; talk E5 owns it.
- `AddOpenTelemetryCollector(...).WithAppForwarding()` — every app sends to the collector instead of the dashboard (lines 101-114). Note the comment on why it doesn't `WaitFor` the on-call Grafana: telemetry for the main backend must flow even if a secondary one is down.
- `AddService` sets `service.namespace` for every application service (lines 235-241).
- `AddExternalService(...).WithHttpHealthCheck("/health")` — systems you don't own still show up with their health (lines 254-257).

**Demo 1 (3 min):** open the application's Aspire dashboard (https://localhost:17000), with both AppHosts already running. Show the resources graph, the console vs structured logs, and one trace of a POST to `/estimations` from [requests.http](../../requests.http) (its first request gets a token from Keycloak as `acme`). Point out that nobody wrote tracing code for that HTTP → RabbitMQ → saga path.

---

## 5. Metrics (18–24)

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

**Show:** [StateMetrics.cs](../../src/Application/Acheve.Application.StateHolder/StateMetrics.cs) — observable gauges: "cases running per state" and "age of the oldest running case". The second one is the best single signal for "something is stuck", and it feeds the **Stuck case** alert.

---

## 6. Logs (24–27)

**Message:** logs are for detail and context. Make them structured so you can query them, and correlate them with traces so you can find them.

Key points:

- **Structured logging:** message templates with named holes, not string interpolation. `"Case number {caseNumber}"` stores `caseNumber` as a field you can filter on in Loki.
- **Source-generated logging** (`[LoggerMessage]`) — faster, no boxing, the template is checked at compile time.
- **Automatic correlation:** every log written inside an `Activity` carries its `TraceId` and `SpanId`. You get "logs for this trace" for free.
- **Scopes add context once.** `CustomerTelemetry.BeginScope` puts `estimation.customer_id` on the current span and on every log written inside the scope, so no log call mentions it.
- **Levels mean something:** Warning = unexpected but handled (rejected callback, chaos injected); Error = needs a human. Noisy logs hide the important ones and cost money.

**Show:**

- [ChaosState.cs:119-123](../../src/Common/Acheve.Common.Chaos/ChaosState.cs) — `[LoggerMessage]` source generation.
- [ImageAnalysisCallbackEndpoints.cs:36-52](../../src/Application/Acheve.Application.Api/Features/ImageAnalysisCallback/ImageAnalysisCallbackEndpoints.cs) — a Warning for a rejected callback with the case number as a field, then an Information log *inside* the case's trace (see the next section for why that matters).
- In the Aspire dashboard: filter structured logs by `caseNumber`, then jump from a log to its trace. In Grafana the same fields are queries: `| estimation_customer_id="acme"` in Loki, `{ span.estimation.customer_id = "acme" }` in Tempo.

---

## 7. Distributed traces (27–33): the heart of the talk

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

**Show:** [PeerService.cs](../../src/Aspire/Acheve.ServiceDefaults/PeerService.cs) — the external systems run on `localhost:<port>`, so HTTP metrics can't tell them apart. Tagging outgoing calls with `peer.service` lets Tempo's service graph name each external system: "is it us or them?" answered on a map.

**Show:** [ChaosState.cs:112](../../src/Common/Acheve.Common.Chaos/ChaosState.cs) — `Activity.Current?.SetTag("chaos.injected", kind)`. Enriching the *current* span is often the cheapest instrumentation you can add. The customer id on the Api request span and the handler spans is the same trick.

**Demo 2 (3 min):** in the Aspire dashboard, open one case's trace: Api → ProcessManager → ImageDownloads → ExternalImageProcessor → (callback) → EstimationProcessor → (callback) → CallbackNotifier (which posts to that customer's own notification endpoint). Show the gap where the saga waits for a callback, the callback span joining back in, and the logs attached to each span. Find the case by the attribute `estimation.case_number`; the traffic generator fills the list, so don't scroll for it.

---

## 8. Grafana as an observability stack (33–42)

**Message:** the Aspire dashboard is for the inner loop. For history, dashboards, alerts and correlation across signals you need a real backend. Grafana LGTM is one example; the OTLP data is the same.

Key points:

- **L**oki (logs), **G**rafana (UI), **T**empo (traces), **M**imir/Prometheus (metrics). `grafana/otel-lgtm` packs them in one container for development.
- Tempo **derives** metrics from traces: service graph and span metrics (RED per endpoint and handler) without writing a single metric.
- Dashboards should answer a question each. The repo's set is a good model ([observability.md](../observability.md)):
  - **Overview** — Is the system healthy right now?
  - **Case flow** — Where do cases slow down or fail?
  - **Messaging** — Are messages flowing, or piling up?
  - **Edges and dependencies** — Is it us or them? (including each customer's notification endpoint)
  - **Chaos run** — What broke, when, and what did customers see?
  - **Service runtime** — Is one process sick?
  - **Keycloak** — Can customers get a token? (logins and failed logins per customer, token latency, recent traces)
- **Alerts on symptoms, not causes:** case failure rate, slow cases (p95), stuck case, error-queue depth, and a customer who was never told (`Customer notification failing`). Users feel symptoms; causes are what you investigate after. Each rule links to the dashboard panel that explains it, and the **Overview** dashboard has a **Firing alerts** panel. 
- **Overview** and **Case flow** have a **Customer** variable, so "is it everyone or just one?" is a dropdown.
- **Case alerts are per customer:** one alert instance each, routed by the notification policy to that customer's internal on-call contact point (`oncall-acme`, ...), anything else to `oncall`. The contacts are emails that can't be delivered without SMTP, so show **Alerting > Notification policies** and the routing preview instead.
- Dashboards and alerts live in the repo ([grafana/](../../src/Aspire/Acheve.AppHost/grafana)) and are reviewed like code.

**Demo 3 — close the ticket (6 min).** Before the talk: start the traffic generator. Its rate follows a 10-minute wave (50% to 150% of 20 cases per minute), so **Cases started** rises and falls on a healthy system; say so before someone asks. During the demo:

1. **Overview** dashboard: all green. Success rate ~100%.
2. In the **external** AppHost's dashboard (https://localhost:17100), on `external-imageprocess`, run **Commands → Chaos: lost-callbacks**. Or let the `chaosmonkey` do it, from the application's dashboard.
3. Wait ~1-2 minutes. **Overview**: success rate drops, case duration rises (the **Customer** variable shows all three customers hit; click an exemplar on the duration panel to open one slow case's trace). (The **Chaos run** dashboard marks the scenario change on its charts.)
4. **Case flow**: time in `WaitingForImagesToBeAnalysed` jumps; the **Wait timeouts** panel's image-analysis line climbs (it now also has an image-download line, so say which one moves). *Where* is answered.
5. **Edges and dependencies**, `external-imageprocess` section: our calls are accepted, but in **Our calls vs callbacks** the callbacks line drops below the calls line and **Callbacks never received** climbs. *Us or them?* Them.
6. Pick a failed case: paste its ticket in **Case number** on Case flow, and its logs in Loki show the request, the waits and the timeout (the logs panel stays empty until you type a case number). Then open its trace in **Explore > Tempo** with `{ span.estimation.case_number = "<ticket>" }`: the analysis request and no callback. *The ticket from the opening slide is answered.*
7. **Alerting**: show **Wait timeouts** firing, and **Case failure rate** with one instance per customer; **Notification policies** shows each going to its own contact point. Switch the scenario back to **Chaos: healthy** and watch it recover.

Alternatives if you want a different story: `down` on `external-imageprocess` (External system failing + Case failure rate), or stop the CallbackNotifier from the Aspire dashboard (Queue backlog, Service down, then Stuck case). See [runtime-faults.md](../runtime-faults.md).

---

## 9. A handful of best practices (42–44)

One slide each, or one slide with all of them. Each has an example in the repo.

1. **Instrument the domain, not only the infrastructure.** "Cases finished by result" answers more than CPU%. → `EstimationMetrics`.
2. **Keep metric labels low-cardinality, and bound the ones that grow.** IDs belong in spans and logs. → `estimation.result` as a tag; `estimation.case_number` only on spans; the customer on metrics only through `CustomerLabels` (known names + `other`).
3. **Use structured logs and IDs that mean something to the business.** Searching by case number or customer beats any grep. → `{caseNumber}` everywhere, `estimation.customer_id` through a scope.
4. **Propagate context everywhere, and repair it where it breaks.** → `traceparent` in the signed callback URL + span links.
5. **Follow semantic conventions and name your own attributes with a prefix.** → `peer.service`, `service.namespace`, `estimation.*`.
6. **Telemetry must be correct too, so test it.** No double counts on retries, no invisible first increments. → `OnAck`, `StartCountersAtZero`, the alert queries that count new HTTP series, and [EstimationMetricsTests.cs](../../test/Application/Acheve.Application.ProcessManager.Tests/Handlers/EstimationMetricsTests.cs).
7. **Cut the noise.** Don't trace health checks; pick log levels on purpose. → the `/health` filter.
8. **Keep code vendor-neutral; route in the collector.** → `UseOtlpExporter()` + `otel-collector.yaml`, which sends a full copy to one backend and a filtered copy to another.
9. **Dashboards answer questions; alerts fire on symptoms.** Store both as code. → `grafana/` folder.
10. **Practice failure before production does it for you.** Chaos + steady traffic show whether your telemetry answers the questions. → `chaosmonkey`, `trafficgenerator`.

---

## 10. Wrap-up (44–45)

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
- [ ] Keycloak starts with the AppHost; run the token request of [requests.http](../../requests.http) (customer `acme`) and keep the file ready for Demo 1. The traffic generator uses its own tokens for `acme`, `globex` and `initech`.
- [ ] Set every chaos scenario to `healthy` before going on stage, and make sure no chaos monkey strategy is running (or start the one you want).
- [ ] Port 3300 free for the on-call Grafana, or ignore it: the main telemetry flows even if it can't start.
- [ ] Pre-open tabs: both Aspire dashboards (ports 17000 and 17100), Grafana Overview, Case flow, Edges, Alert rules, and Explore with the Tempo data source.
- [ ] Backup: screenshots or a short recording of Demo 3 in case the network or Docker misbehaves. The `lgtm-data` volume keeps telemetry between runs, so a rehearsal the day before also leaves history to show.
- [ ] Bump the IDE/terminal font size and the Grafana zoom.

## Files to have open in the IDE

| Section | File |
| --- | --- |
| 2. Instrumentation | [Extensions.cs](../../src/Aspire/Acheve.ServiceDefaults/Extensions.cs), [Constants.cs](../../src/Common/Acheve.Common.Shared/Constants.cs) |
| 3. OpenTelemetry | [otel-collector.yaml](../../src/Aspire/Acheve.AppHost/otel-collector.yaml) |
| 4. Aspire | [AppHost.cs](../../src/Aspire/Acheve.AppHost/AppHost.cs) |
| 5. Metrics | [EstimationMetrics.cs](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationMetrics.cs), [EstimationSaga.cs](../../src/Application/Acheve.Application.ProcessManager/Handlers/EstimationSaga.cs), [StateMetrics.cs](../../src/Application/Acheve.Application.StateHolder/StateMetrics.cs) |
| 6. Logs | [ChaosState.cs](../../src/Common/Acheve.Common.Chaos/ChaosState.cs), [ImageAnalysisCallbackEndpoints.cs](../../src/Application/Acheve.Application.Api/Features/ImageAnalysisCallback/ImageAnalysisCallbackEndpoints.cs) |
| 7. Traces | [CallbackTracing.cs](../../src/Common/Acheve.Common.Shared/CallbackTracing.cs), [CallbackSigner.cs](../../src/Common/Acheve.Common.Shared/CallbackSigner.cs), [PeerService.cs](../../src/Aspire/Acheve.ServiceDefaults/PeerService.cs) |
| 8. Grafana | [grafana/dashboards](../../src/Aspire/Acheve.AppHost/grafana/dashboards), [grafana/provisioning/alerting.yaml](../../src/Aspire/Acheve.AppHost/grafana/provisioning/alerting.yaml) |
