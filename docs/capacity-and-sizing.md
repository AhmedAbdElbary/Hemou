# Capacity and Sizing (M11, `v1.0.0`)

This document records the **measured** M11 load, backup and chaos results on local hardware, and gives **unmeasured** sizing guidance for the medium-scale target (500 users, ~500k documents). The two are kept separate on purpose: nothing in the production section was measured.

Load tool: Apache JMeter 5.6.3 (Apache-2.0), plans in [`tests/Hemou.LoadTests`](../tests/Hemou.LoadTests/README.md).

## 1. Test environment (measured)

| Item | Value |
| :--- | :--- |
| Host | Intel Core i7-10750H (6C/12T), 47.9 GB RAM, Windows, Docker Desktop 29.9.3 |
| Docker VM | **1 vCPU, 4.8 GB RAM** (shared by every container below and the JMeter container) |
| Stack | `docker-compose.yml` + `docker-compose.local.yml` + a benchmark-only override (isolated project, `m11b-*` containers): Caddy (TLS), `hemou-api`, `web`, PostgreSQL 17 + pgvector, Keycloak, mock internal API |
| Models | Ollama on the same VM, CPU only: `llama3.2:3b` (chat), `qwen3-embedding:0.6b` (1024-dim embeddings) |
| Network path | JMeter runs in Caddy's network namespace and called `https://localhost:443` (Caddy's in-container port at the time of the run; Caddy now runs non-root on `8443`, see ADR 0015), so every request goes through TLS termination, HSTS headers and the reverse proxy |
| Corpus | `samples/knowledge` (LocalFolder source) plus uploads: 63 documents in `knowledge.documents` at the end of the runs |
| Auth | Real Keycloak tokens (`engineer`, `admin`) from the demo realm |
| Date | 2026-12-02 |

### Benchmark-only overrides

These were set only in the benchmark override file, never in the committed Compose files:

| Setting | Value | Why |
| :--- | :--- | :--- |
| `Hemou__Security__RateLimit__{Api,Chat,Upload}RequestsPerMinute` | `10000` | All JMeter threads share one token, so the default per-user limiter would measure itself (see §2.1) |
| `Hemou__Resilience__RequestTimeoutSeconds`, `Hemou__Ai__RequestTimeoutSeconds` | `240` | Attempt to get a grounded CPU answer through (see §2.3) |
| `Hemou__Ingestion__Sources__0__*` | LocalFolder `/data/knowledge` (read-only mount of `samples/knowledge`) | The ingestion worker does not start without at least one configured source, even for upload-only use |

## 2. Load test results (measured, local hardware)

### 2.1 Document-catalog search, default rate limits

`search.jmx`, 50 threads, 30 s ramp, 120 s, one shared `engineer` token.

| Requests | `200` | `429` |
| ---: | ---: | ---: |
| 10,314 | 600 | 9,714 |

600 successes is exactly 120 requests/min × 5 one-minute windows: the per-user limiter works as designed. This run is evidence for the limiter, not for latency.

### 2.2 Document-catalog search, limits lifted

`search.jmx`, 50 threads, 120 s.

| Requests | Errors | Throughput | p50 | p90 | p95 | p99 | Max |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10,097 | 0 (0 %) | 84.62 req/s | 5 ms | 21 ms | **33 ms** | 403 ms | 2,211 ms |

`search.jmx` exercises `GET /api/knowledge/documents?search=...`, the **document-catalog search** (metadata/title filter over `knowledge.documents`), not the hybrid vector + full-text retrieval used by chat. This run therefore shows the HTTP/TLS/proxy/auth path stays fast under load; it is **not** hybrid-retrieval evidence.

Hybrid-retrieval latency comes from the isolated M7 benchmark on a 100k-chunk corpus ([m007-benchmark-report.md](plans/m007-benchmark-report.md)): DB-only `SearchCandidatesAsync` p95 **108 ms** at concurrency 1 and **520 ms** at concurrency 4 (a 20 ms miss); the full `HybridSearchQueryHandler` pipeline p95 was 100 ms (c1) and 246 ms (c4), excluding real query embedding.

### 2.3 Chat and time to first token

| Run | Result |
| :--- | :--- |
| `chat-ttft.jmx`, 2 threads, 150 s | 145 requests, 0 errors, p95 614 ms. Every response was the **abstention path** ("insufficient supporting sources"), so this is **not** an LLM TTFT measurement. The plan's questions did not satisfy `AbstentionFallbackRequireKeywordHit`, which requires a full-text match on the query terms even when vector similarity is high (0.70 here). |
| Grounded question ("What does the pump skid supply?", `admin`), single request | `503` "AI provider failed before the first token" after 15.7 s (default timeout) and again after ~102 s with 240 s timeouts. |
| Raw Ollama `llama3.2:3b`, one 10-token generate | 27.4 s wall clock. |

**CPU TTFT p95 < 8 s: not verifiable on this host.** Both models (≈3.8 GB) share a single vCPU and 4.8 GB with the whole stack, so the model is swapped and CPU-starved. The best available evidence is the M7 isolated measurement of **3.52 s warm CPU TTFT p95** (see `M9-A21` in [assumptions-and-decisions.md](assumptions-and-decisions.md)). Re-measure on hardware that matches §4 before claiming this SLO.

### 2.4 Ingestion

| Run | Result |
| :--- | :--- |
| `ingestion.jmx` uploads, 2 threads, 60 s | 58 × `202`, 0 errors, 1.02 uploads/s, p50 39 ms, p95 134 ms |
| Worker drain, `MaxConcurrency = 1` | **5.66 documents/min** over 3.01 min. Each document was ≈92 words (under one page). Per-job average 12.6 s, p95 25.6 s, dominated by CPU embedding calls |

**Ingestion ≥ 50 pages/min on CPU: not met locally.** Uploading is cheap; parsing, embedding and indexing on one shared vCPU is the bottleneck.

### 2.5 Mixed workload

`mixed-500-users.jmx`, **100** threads (not 500: the 1-vCPU VM is the limit), 30 s ramp, 180 s.

| Sampler | Requests | p50 | p95 | p99 | Notes |
| :--- | ---: | ---: | ---: | ---: | :--- |
| Document-catalog search | 6,184 | 17 ms | 156 ms | 551 ms | 34.56 req/s |
| Chat | 1,750 | 63 ms | 453 ms | 18,742 ms | Mostly abstentions |
| `/api/health` | 877 | 5,035 ms | 5,200 ms | n/a | Equals the 5 s AI health-check timeout against a contended Ollama |
| **Total** | **8,811** | | | | **0 errors (0 % 5xx), all `200`, 47.8 req/s** |

Container memory after the run: api 193 MiB / 512 MiB, PostgreSQL 191 MiB / 512 MiB, Caddy 33 MiB / 128 MiB.

SLO **HTTP 5xx < 0.1 %: met** at 100 threads. The 500-user run was not executed on this hardware.

### 2.6 SLO summary

| SLO (AC-M11-4) | Local result |
| :--- | :--- |
| Search p95 < 500 ms (excluding LLM) | Document-catalog search **met**: 33 ms (50 threads), 156 ms (100-thread mixed). Hybrid retrieval (M7, 100k chunks, isolated): 108 ms c1 / 520 ms c4 DB-only (c4 missed by 20 ms), 100 ms c1 / 246 ms c4 full handler |
| HTTP 5xx < 0.1 % | **Met**: 0 % across all runs |
| CPU TTFT p95 < 8 s | **Not verifiable locally**; M7 isolated measurement 3.52 s |
| Ingestion ≥ 50 pages/min (CPU) | **Not met locally**: 5.66 documents/min on 1 shared vCPU |
| 500 concurrent users | **Not executed**: 100 threads was the local ceiling |

## 3. Backup, restore and chaos (measured)

Scripts: `scripts/ops/backup-local.ps1`, `scripts/ops/restore-verify-local.ps1`, `scripts/ops/chaos-container-kill.ps1`. Procedure: [`runbooks/backup-restore.md`](runbooks/backup-restore.md), [`runbooks/dr-drill.md`](runbooks/dr-drill.md).

**Backup**

| Artifact | Size |
| :--- | ---: |
| `hemou.pg.dump` | 1,488,455 B |
| `blobs.tar.gz` (5 content-addressed blobs, 48 KB raw) | 2,751 B |
| `manifest.sha256` | checksums for both |

**Restore verification:** PASS. The restored database matches the live one: `schemaversions = 20`, `documents = 63`, `audit_entries = 1902`.

**Chaos:** the host PID is SIGKILLed so the container exits like a crash and `restart: unless-stopped` applies. (`docker kill` marks the container as manually stopped and suppresses the restart.)

| Container | Recovered (healthy) | `RestartCount` |
| :--- | ---: | ---: |
| `api` | 9–11 s | +1 |
| `pg` | 14 s | +1 |
| `caddy` | 19 s | +1 |

No data was lost: documents and audit entries were 63 / 1902 before and after. `GET /api/audit/verify` returned `{"status":"Valid","message":"chain valid","checkedEntries":1902,"missingPayloads":0}`, and Caddy → API returned `200` after recovery.

## 4. Production sizing guidance (estimates, not measured)

Target from the PRD: 500 users, ~500k documents, single application VM plus managed PostgreSQL, 99.9 % availability.

| Assumption | Value |
| :--- | :--- |
| Active users at peak | 500, ~1 search and ~0.2 chat turns per user-minute → ~8 search req/s and ~2 chat req/s at peak |
| Chunks | ~10 per document → ~5M chunks |
| Vector storage | 5M × 1024 dims × 4 B ≈ 20 GB raw; HNSW roughly 1.5–2× → ~30–40 GB |
| Full-text index and metadata | ~10–15 GB |

| Component | Suggested starting size | Reasoning |
| :--- | :--- | :--- |
| Managed PostgreSQL (pgvector) | 8 vCPU, 64 GB RAM, 250 GB+ SSD, PITR on, TLS required | Keep the HNSW index mostly in memory; vector recall latency degrades sharply once it spills to disk |
| Application VM (Caddy, API, web, workers, observability) | 8 vCPU, 32 GB RAM | Search measured 84 req/s on one shared vCPU with a tiny corpus; the peak estimate is ~10 req/s, so headroom goes to ingestion workers |
| Ingestion workers | Raise `Hemou:Ingestion:MaxConcurrency` to 4–8 | Local drain was serial and embedding-bound |
| LLM serving | GPU host with vLLM (OpenAI-compatible) or a hosted provider | CPU Ollama cannot serve ~2 concurrent chat req/s with TTFT under 8 s; GPU TTFT target is < 3 s |
| Embeddings | GPU or hosted embeddings for the initial 500k-document backfill | At the measured local rate the backfill would take months; a GPU embedder is required for a practical backfill |

Validate this sizing before go-live: rerun `mixed-500-users.jmx` with 500 threads (one token per simulated user, limits at production values) against the target VM and database, for at least a 300 s steady-state window after a 60 s warm-up.

## 5. Known limits and deferred items

- **Single-instance state:** the approval-event SSE replay buffer (`M5-A6`) and the in-memory per-user tool rate limiter (`LA-14`) are per-process. They are correct for the single-VM `v1.0.0` topology and must move to shared storage before running more than one API instance.
- **Host loss:** RTO for a full VM rebuild is 2 h (`scripts/ops/reprovision-vm.sh`), which exceeds the 99.9 % monthly downtime budget (~43.8 min). This is an accepted, documented risk for `v1.0.0`; see [`runbooks/dr-drill.md`](runbooks/dr-drill.md).
- **Health latency:** `/api/health` waits for the AI health check, so its latency equals the AI timeout when the model host is saturated. Use `/api/health` for liveness only together with the container health checks, not as a latency probe.
