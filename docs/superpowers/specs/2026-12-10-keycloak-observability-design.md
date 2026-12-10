# Keycloak observability: design

A small change.

## Intent

Material for the talks: telemetry from something we didn't write, in the same Grafana as our services. RabbitMQ already shows this for metrics; Keycloak adds that a third-party Java server joins our .NET traces with configuration only.

## Goals

- The collector scrapes Keycloak's Prometheus metrics, and Tempo receives its traces.
- A new **Estimations / Keycloak** dashboard; the existing dashboards stay as they are.
- The same data in the on-call Grafana, as with RabbitMQ.
- A short mention in talks I1, M5 and M1, and the Keycloak row in `docs/observability.md`.

## Non-goals and anti-goals

- No alerts, no Keycloak logs, no changes to existing dashboards.
- No experimental Keycloak features (so no OTLP metrics export).
- Must not break the E5 blindfold: the on-call Grafana still shows nothing about chaos or the tools.

## Approaches

| Option | Trade-off |
| --- | --- |
| Scraped metrics only | Smallest, but repeats the RabbitMQ point |
| **Scraped metrics and traces (chosen)** | Something new to say, with supported features only |
| Metrics and traces over OTLP | A "scrape or push" discussion, but metrics export is experimental and renames the metrics |

## Design

- **Keycloak** (AppHost): turn on metrics, user event metrics with the `realm` and `clientId` tags, HTTP latency histograms, and tracing. Its traces go to the collector with the service name `keycloak`.
- **Collector:** a `prometheus/keycloak` receiver for `/metrics` on the management port, sent to both Grafanas, like the RabbitMQ pipelines. Keycloak serves HTTPS with the development certificate.
- **On-call copy:** the application filter drops traces without `service.namespace = application`, so Keycloak's traces need that attribute (or an equivalent way through the filter).

## The dashboard

| Row | Panels |
| --- | --- |
| Logins | Logins by customer · Failed logins by customer and error |
| Requests | Token endpoint latency (p95) · Requests by status |
| Health (builder's addition, not asked for) | JVM memory · Database connections |
| Traces | Recent Keycloak traces, to open one on stage |

It lives with the others in `grafana/dashboards`, so the on-call Grafana gets it too.

## What traces will show

- Keycloak's spans join a .NET trace when the traffic generator renews a token, and when the Api first reads Keycloak's metadata. Token requests from `requests.http` are traces of their own.
- **Keycloak will be a minor node on the service map.** Its busiest caller is the traffic generator, which the map hides on purpose. This design leaves that filter alone; the talks show Keycloak in a trace, not on the map.

## Checks

- With both AppHosts running: the dashboard's panels have data, a wrong secret appears as a failed login, and Tempo has a trace with a Keycloak span under a .NET span.
- The existing tests pass, including `OncallGrafanaTests`.

## Left to the builder

Option and variable names, how the trace endpoint and TLS are set, panel layout, and the wording in the docs.
