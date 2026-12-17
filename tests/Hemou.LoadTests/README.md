# Hemou Medium-Scale Load Tests (Apache JMeter 5.6.3, Apache-2.0)

This directory contains **Apache JMeter** (Apache-2.0) test plans for validating Hemou's production SLOs up to **500 concurrent users** against ~500k-document capacity assumptions.

> **License policy:** Apache JMeter (Apache-2.0) is the bundled load-testing tool. `k6` (AGPLv3) is **not** bundled in this repository; teams may optionally run external `k6` scripts outside this repo if desired.

## Test Plans

| File | Endpoint | SLO Target |
| :--- | :--- | :--- |
| `search.jmx` | `GET /api/knowledge/documents` | p95 < 500 ms (excl. LLM), 5xx < 0.1% |
| `chat-ttft.jmx` | `POST /api/chat/stream` | TTFT (`Latency` in JTL) p95 < 8 s (CPU) / < 3 s (GPU) |
| `ingestion.jmx` | `POST /api/ingestion/uploads` | >= 50 pages/min on CPU |
| `mixed-500-users.jmx` | 70% search, 20% chat, 10% health | Sustained 500-user workload |

## Methodology: Warm-up & Measurement Windows

1. **Warm-up:** Use `rampSeconds` (default `30s`–`60s`) to warm JIT, PostgreSQL shared buffers, and HNSW index pages before evaluating SLOs.
2. **Measurement window:** Evaluate p50/p95/p99 latency and 5xx error rate over the steady-state `durationSeconds` window (`300s`+ for mixed-500-users) alongside the 30-day rolling availability SLO.

## Running

```bash
export HEMOU_LOAD_HOST=hemou.example.com
export HEMOU_LOAD_PORT=443
export HEMOU_LOAD_PROTOCOL=https
export HEMOU_LOAD_BEARER_TOKEN="<oidc-jwt>"
./run-load-test.sh mixed-500-users.jmx
```

```powershell
$env:HEMOU_LOAD_HOST = "localhost"
$env:HEMOU_LOAD_PORT = "5000"
$env:HEMOU_LOAD_PROTOCOL = "http"
$env:HEMOU_LOAD_BEARER_TOKEN = "<oidc-jwt>"
.\run-load-test.ps1 -Plan search.jmx -Users 50 -DurationSeconds 60
```

HTML reports are generated in `tests/Hemou.LoadTests/out/<plan>-<timestamp>/report/index.html`.

### Notes from the M11 benchmark run

- JMeter runs inside a container, so `localhost` means the JMeter container itself. To target a local Compose stack, set `HEMOU_LOAD_DOCKER_NETWORK=container:hemou-caddy` (share the proxy's network namespace) with host `localhost`, port `8443` (Caddy's unprivileged in-container HTTPS port), protocol `https`.
- Java does not send SNI for dotless host names such as `localhost`; the bundled `Caddyfile` sets `default_sni` so the handshake still succeeds.
- `ingestion.jmx` uploads `sample.txt` (a synthetic specification) by default; override with `-JuploadFile=/tests/<file>`.
- The per-user rate limiter (`Hemou:Security:RateLimit`) returns `429` once a single token exceeds its budget. Use one token per real user, or raise the limits in a benchmark-only override, before measuring latency.
- Measured local results and production sizing guidance live in [`docs/capacity-and-sizing.md`](../../docs/capacity-and-sizing.md).
