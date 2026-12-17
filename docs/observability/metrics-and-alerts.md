# Observability, SLOs, Metrics & Alerts

## 1. Permissive-Licensed Stack

Hemou ships exclusively permissive-licensed observability components:

| Component | License | Role |
| :--- | :--- | :--- |
| **OpenTelemetry Collector Contrib** | Apache-2.0 | Receives OTLP (gRPC `:4317`, HTTP `:4318`) from `Hemou.Api`; exports Prometheus metrics on `:8889` and OTLP traces/logs/metrics to Aspire Dashboard |
| **Prometheus** | Apache-2.0 | Scrapes OTel Collector & Pushgateway, evaluates SLO/ops alert rules, retains 30d TSDB |
| **Alertmanager** | Apache-2.0 | Routes alerts to webhook receiver, applies inhibition rules |
| **Prometheus Pushgateway** | Apache-2.0 | Receives batch operational metrics from backup & TLS cert-expiry scripts |
| **.NET Aspire Dashboard** | MIT | Primary traces/logs/metrics UI (`BrowserToken` auth in prod, anonymous in local dev) |
| **Perses** *(optional)* | Apache-2.0 | Dashboard definition provided at `docker/observability/perses/hemou-overview.json` |

> **Policy note:** AGPL-licensed tools (e.g., Grafana) are never bundled in this repository. External bring-your-own Grafana can query Prometheus if desired.

## 2. Service Level Objectives (SLOs)

| SLI | Production Target | Local-Mode Target | Measurement Window |
| :--- | :--- | :--- | :--- |
| **Availability** (non-5xx ratio) | **99.9%** (`43.8 min/mo` error budget) | Best-effort | 30-day rolling |
| **HTTP 5xx Error Rate** | **< 0.1%** | < 1.0% | 5m sustained |
| **Search Latency p95** (excl. LLM) | **< 500 ms** | < 1500 ms | 5m sustained |
| **Chat TTFT p95** | **< 8 s** (CPU) / **< 3 s** (GPU) | < 15 s (CPU) | Sustained load window |
| **Ingestion Throughput** | **>= 50 pages/min** (CPU) | Best-effort | Sustained batch |

## 3. Metrics Catalog

### ASP.NET Core & OTel HTTP Metrics (via OTel Collector `:8889`)
- `http_server_request_duration_seconds_count{http_response_status_code, http_route}`
- `http_server_request_duration_seconds_bucket{http_route="/api/knowledge/documents", le}`

### Application Operational Metrics (`OpsMetrics`)
Emitted by the M11 `OpsMetrics` observable-gauge class (owned by the config workstream) via meter `Hemou`:
- `hemou_outbox_pending_messages` — current count of undispatched transactional outbox messages.
- `hemou_ingestion_jobs_pending` — current count of queued/running ingestion jobs.
- `hemou_ingestion_jobs_failed_total` — cumulative count of failed/dead-lettered ingestion jobs.

### Operational Script Metrics (via Pushgateway `:9091`)
- `hemou_backup_last_success_timestamp_seconds` — Unix epoch seconds of last successful backup (`scripts/ops/backup-local.sh` / `.ps1`).
- `hemou_backup_last_status` — `1` on success, `0` on failure.
- `hemou_tls_cert_expiry_timestamp_seconds` — Unix epoch seconds when the active TLS certificate expires (`scripts/ops/cert-expiry-check.sh`).

## 4. Alert Catalog (`docker/observability/rules/hemou-alerts.yml`)

| Alert | Severity | Condition | `for` |
| :--- | :--- | :--- | :--- |
| `HemouApiDown` | `critical` | `up{job="otel-collector"} == 0` or `absent(http_server_request_duration_seconds_count)` | `2m` |
| `HemouErrorBudgetBurnFast` | `critical` | 5xx ratio > `1.44%` (14.4x burn on 99.9% SLO) over both `1h` and `5m` | `2m` |
| `HemouErrorBudgetBurnSlow` | `warning` | 5xx ratio > `0.6%` (6x burn on 99.9% SLO) over both `6h` and `30m` | `15m` |
| `HemouHigh5xxRate` | `warning` | 5xx ratio > `0.1%` over `5m` | `5m` |
| `HemouSearchLatencyP95High` | `warning` | `histogram_quantile(0.95, ... /api/knowledge/documents)` > `0.5s` | `5m` |
| `HemouOutboxQueueDepthHigh` | `warning` | `hemou_outbox_pending_messages > 100` | `5m` |
| `HemouIngestionQueueDepthHigh` | `warning` | `hemou_ingestion_jobs_pending > 50` | `10m` |
| `HemouIngestionFailures` | `warning` | `increase(hemou_ingestion_jobs_failed_total[15m]) > 0` | `1m` |
| `HemouTlsCertificateExpiringSoon` | `warning` | `(hemou_tls_cert_expiry_timestamp_seconds - time()) < 14d` | `15m` |
| `HemouBackupStale` | `critical` | `(time() - hemou_backup_last_success_timestamp_seconds) > 26h` | `15m` |
| `HemouBackupFailed` | `critical` | `hemou_backup_last_status == 0` | `5m` |

**Inhibition rules (`alertmanager.yml`):**
- `HemouApiDown` inhibits other `warning`/`critical` alerts for the same `job`.
- `HemouErrorBudgetBurnFast` inhibits `HemouErrorBudgetBurnSlow`.

## 5. Privacy & Zero-Leakage Guarantee

- `Hemou:Observability:CaptureGenAiContent` defaults to `false`: document text, user prompts, and LLM completions are never exported as span/log attributes.
- `SensitiveDataScrubbingProcessor` and `SensitiveLogScrubbingProcessor` redact `Authorization` headers, cookies, and JWT-shaped strings before OTLP export.
- All alert rules and dashboards operate strictly on aggregate counts, histograms, and infrastructure timestamps.

## 6. Validating Alert Rules

```bash
./scripts/ops/test-alert-rules.sh
```
```powershell
.\scripts\ops\test-alert-rules.ps1
```
