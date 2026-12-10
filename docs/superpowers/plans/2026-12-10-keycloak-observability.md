# Keycloak Observability Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Keycloak's metrics and traces in both Grafanas, with their own dashboard, as material for the talks.

**Architecture:** The AppHost turns on Keycloak's metrics and tracing with environment variables. Keycloak pushes traces to the existing collector over OTLP; the collector scrapes its metrics, as it does for RabbitMQ. A new provisioned dashboard shows both.

**Tech Stack:** Aspire 17 AppHost, Keycloak 26.8, OpenTelemetry Collector contrib 0.166.0, grafana/otel-lgtm 0.41.2, xunit.v3 + Shouldly.

**Spec:** `docs/superpowers/specs/2026-12-10-keycloak-observability-design.md`

## Global Constraints

- No experimental Keycloak features: no `opentelemetry-metrics`, no OTLP logs.
- No alerts, no Keycloak logs, no changes to existing dashboard files.
- The on-call Grafana shows nothing about chaos or the tools: the new dashboard must not contain `chaos`, `monkey` or `trafficgenerator`.
- Dashboard: title `Estimations / Keycloak`, uid `estimations-keycloak`.

## Facts already verified (don't rediscover)

Tested on Keycloak 26.8.2 against a TLS collector on an isolated Docker network, and read from the running AppHost's containers:

- Aspire already gives the `keycloak` container `KC_FEATURES=opentelemetry`, `OTEL_SERVICE_NAME=keycloak`, HTTPS on the management port (9000, endpoint name `management`) and the development certificate at `/usr/lib/ssl/aspire/cert.pem`.
- Keycloak (Java) needs `KC_TELEMETRY_ENDPOINT` and `KC_TRUSTSTORE_PATHS` set explicitly to reach the collector over TLS.
- User event metrics need no extra feature flag.
- Metric names: `keycloak_user_events_total{realm,client_id,event,error}`, `http_server_requests_seconds_{bucket,count}{uri,status,method}`, `jvm_memory_used_bytes{area}`, `agroal_{active,available,awaiting}_count`.
- The token route is `/realms/{realm}/protocol/{protocol}/token`, in both the `uri` metric label and the `http.route` span attribute.
- A `traceparent` on the token request is honoured.

## Review Focus

1. The first failed login of a kind creates its counter at 1: the panel must show it (Task 2).
2. Keycloak restarts and its counters reset: no negative values (Task 2).
3. Admin console logins (realm `master`) must not appear as customer logins (Task 2).
4. Keycloak emits thousands of database spans while it starts and imports the realm: the traces panel must list only token requests (Task 2).
5. With no traffic, the login panels must read 0 or be flat, not show an error (Task 3).

---

### Task 1: Keycloak sends its telemetry

**Files:**
- Modify: `src/Aspire/Acheve.AppHost/AppHost.cs` (the `keycloak` resource and the `otel-collector` resource)
- Modify: `src/Aspire/Acheve.AppHost/otel-collector.yaml`

**Interfaces:**
- Produces: Prometheus series with `job="keycloak"`; traces with `service.name=keycloak`, `service.namespace=application`.

- [ ] **Step 1: Set Keycloak's environment** with `WithEnvironment` on the `keycloak` resource:

| Variable | Value |
| --- | --- |
| `KC_METRICS_ENABLED` | `true` |
| `KC_EVENT_METRICS_USER_ENABLED` | `true` |
| `KC_EVENT_METRICS_USER_TAGS` | `realm,clientId` |
| `KC_HTTP_METRICS_HISTOGRAMS_ENABLED` | `true` |
| `KC_TRACING_ENABLED` | `true` |
| `KC_TELEMETRY_RESOURCE_ATTRIBUTES` | `service.namespace=application` |
| `KC_TRUSTSTORE_PATHS` | `/usr/lib/ssl/aspire/cert.pem` |

- [ ] **Step 2: Wire the collector.** Keep the `AddOpenTelemetryCollector(...)` result in a variable named `collector`. Give it `KEYCLOAK_METRICS_ENDPOINT` = `keycloak.GetEndpoint("management").Property(EndpointProperty.HostAndPort)`. Then set on `keycloak`: `KC_TELEMETRY_ENDPOINT` = `collector.GetEndpoint("grpc")`. No `WaitFor` between the two.

- [ ] **Step 3: Scrape in `otel-collector.yaml`.** Add receiver `prometheus/keycloak`: `job_name: keycloak`, `scrape_interval: 15s`, `scheme: https`, `tls_config.insecure_skip_verify: true`, target `${env:KEYCLOAK_METRICS_ENDPOINT}`. Add pipelines `metrics/keycloak` (exporter `otlp_grpc/lgtm`) and `metrics/keycloak-oncall` (exporter `otlp_grpc/oncall`), both with processor `batch`. Update the file's header comment and the AppHost comments.

Traces need no collector change: the `service.namespace` attribute lets them through `filter/oncall-application`.

- [ ] **Step 4: Check the build and the collector config**

```bash
dotnet build src/Aspire/Acheve.AppHost
```

```bash
docker run --rm -v "$PWD/src/Aspire/Acheve.AppHost/otel-collector.yaml:/c.yaml:ro" -e ASPIRE_ENDPOINT=https://a:1 -e ASPIRE_API_KEY=x -e LGTM_OTLP_ENDPOINT=l:1 -e ONCALL_OTLP_ENDPOINT=o:1 -e RABBITMQ_PROMETHEUS_ENDPOINT=r:1 -e KEYCLOAK_METRICS_ENDPOINT=k:1 ghcr.io/open-telemetry/opentelemetry-collector-releases/opentelemetry-collector-contrib:0.166.0 validate --config=/c.yaml
```

Expected: build succeeds; `validate` exits 0 with no output.

- [ ] **Step 5: Commit** — `Send Keycloak's metrics and traces to Grafana`

---

### Task 2: The Keycloak dashboard

**Files:**
- Create: `src/Aspire/Acheve.AppHost/grafana/dashboards/keycloak.json`
- Create: `test/Aspire/Acheve.AppHost.Tests/KeycloakDashboardTests.cs`

**Interfaces:**
- Consumes: the series and attributes of Task 1.
- Produces: dashboard uid `estimations-keycloak`.

- [ ] **Step 1: Write the failing tests.** Read the checked-in `keycloak.json` (make `OncallGrafanaTests.RepositoryRoot` internal and reuse it). `Query(title)` below returns the `expr` (or `query`) of the panel with that title.

```csharp
[Theory]
[InlineData("Logins by customer", "error=\"\"")]
[InlineData("Failed logins by customer and error", "error!=\"\"")]
public void Login_panels_count_customers_only_and_survive_new_and_reset_counters(string panel, string errorFilter)
{
    var query = Query(panel);

    query.ShouldContain("realm=\"estimations\"");
    query.ShouldContain("event=\"client_login\"");
    query.ShouldContain(errorFilter);
    query.ShouldContain("* 0)");        // a series that didn't exist a minute ago counts from zero
    query.ShouldContain("clamp_min(");  // a restart resets the counters
}

[Fact]
public void Traces_panel_lists_only_token_requests() =>
    Query("Recent Keycloak traces").ShouldContain("span.http.route = \"/realms/{realm}/protocol/{protocol}/token\"");
```

- [ ] **Step 2: Run them**

```bash
dotnet run --project test/Aspire/Acheve.AppHost.Tests
```

Expected: the three new cases FAIL (`keycloak.json` not found).

- [ ] **Step 3: Create the dashboard.** Copy the top-level properties of `messaging.json` (tags, refresh, time range, links, datasource uids `prometheus` / `tempo`). Description: `Who is logging in, and is the identity provider healthy?` Four rows, two panels of width 12 per row, the traces table at width 24. Every panel has a one or two sentence `description`.

With `m` = `keycloak_user_events_total{realm="estimations", event="client_login", <errorFilter>}`:

| Row | Panel | Query |
| --- | --- | --- |
| Logins | Logins by customer | `sum by (client_id) (clamp_min(m - (m offset 1m or m * 0), 0))`, `error=""`, legend `{{client_id}}`, `noValue` 0 |
| Logins | Failed logins by customer and error | `sum by (client_id, error) (...)` the same, `error!=""`, legend `{{client_id}}: {{error}}`, `noValue` 0 |
| Requests | Token endpoint latency (p95) | `histogram_quantile(0.95, sum by (le) (rate(http_server_requests_seconds_bucket{job="keycloak", uri="/realms/{realm}/protocol/{protocol}/token"}[5m])))`, unit `s` |
| Requests | Requests by status | `sum by (status) (rate(http_server_requests_seconds_count{job="keycloak", uri!~"/(health\|metrics).*"}[1m]))`, unit `reqps` |
| Health | JVM memory | `sum by (area) (jvm_memory_used_bytes{job="keycloak"})`, unit `bytes` |
| Health | Database connections | `sum(agroal_active_count{job="keycloak"})` active, `..._available_count` idle, `..._awaiting_count` waiting |
| Traces | Recent Keycloak traces | TraceQL `{ resource.service.name = "keycloak" && span.http.route = "/realms/{realm}/protocol/{protocol}/token" }`, `tableType` traces, limit 20 |

(`\|` is only table escaping: the query has a plain `|`.) The two login panels' descriptions say the value is the logins in the last minute.

- [ ] **Step 4: Run the tests again**

Expected: all PASS, including `Copies_every_dashboard_but_chaos_run`, which now covers the new file.

- [ ] **Step 5: Commit** — `Add the Keycloak dashboard`

---

### Task 3: Docs and end-to-end check

**Files:**
- Modify: `docs/observability.md` (tables "Where the data comes from" and "Dashboards")
- Modify: `.claude/skills/investigating-incidents/references/signals.md` (dashboards table)
- Modify: `docs/talks/I1-do-you-know-what-your-system-is-doing.md`, `M5-one-ticket-three-problems.md`, `M1-tracing-across-a-bus-and-systems-you-dont-own.md`

- [ ] **Step 1: Write the docs.**
  - `observability.md`: a `Keycloak` source row (logins per customer, HTTP, JVM and database pool metrics, scraped on port 9000; traces over OTLP) and a **Keycloak** dashboard row.
  - `signals.md`: `estimations-keycloak` — "Can customers get a token? Logins and failures per customer".
  - I1 and M5: add Keycloak next to RabbitMQ where the scrape is explained and in the pipeline diagram; recheck any line numbers those talks cite for `otel-collector.yaml` and `AppHost.cs`.
  - M1: one outline point — a third-party Java server joins our trace with configuration only; show it in a trace, because the service map hides the traffic generator.

- [ ] **Step 2: Start both AppHosts from this worktree.** Another copy may already be running on the same fixed ports: ask the user to stop it, don't stop it yourself. Then press Start on the traffic generator.

- [ ] **Step 3: Check, in the main Grafana and in the on-call Grafana**
  - Every panel of **Estimations / Keycloak** has data.
  - Send one token request with a wrong secret (the first request of `requests.http`, secret changed only in the request you send): it appears under **Failed logins** as `acme: invalid_client_credentials` within a minute.
  - Tempo has a trace with a `keycloak` span under a `trafficgenerator` span (main Grafana only).
  - `docker inspect` of the keycloak container shows `KC_TELEMETRY_ENDPOINT=https://otel-collector.dev.internal:4317`, and its logs have no export or certificate errors.
  - Stop the traffic generator: the login panels fall to 0 without errors.
  - **Overview > Services** now lists `keycloak`, as it lists `rabbitmq`, so the **Service down** alert covers it. Report this to the user.
  - Look at **Edges and dependencies > Service map** and report how Keycloak shows there.

- [ ] **Step 4: Commit** — `Document Keycloak observability`
