# M9 router benchmark — multi-profile Auto-fallback search (CPU)

Measures `HybridSearchQuery` with an ambiguous query that has no routing signals, so `RuleAndLlmQueryRouter` falls back to all permitted profiles (`docs`, `code`, `api_specs`). Each profile is embedded and searched in its own branch, with ACL and profile filters applied in SQL before ranking, and the branches are fused with rank-only RRF. LLM classification is OFF (the default).

## Scope of this evidence (read first)

- **Measured here:** a p95 of **386.6 ms** for the 3-profile Auto-fallback search over **9,000 chunks** (3,000 per profile), using **fake** in-process query embeddings, so model inference is excluded. The peak working set of the **test process** was **147 MB**.
- **Not measured here:** real-model CPU TTFT, and full multi-container RAM (API + Postgres + Ollama + workers) within the 4.8 GB target.
- **Coordinator acceptance (M9-A21):** the Coordinator accepted the 4.8 GB CPU-only hardware scope for M9 on this basis. M7 already measured real Ollama TTFT at **3.52 s warm CPU p95**, against the < 8 s target. Full multi-container RAM and the 500-user load benchmark will be verified in the **M11 JMeter** run, not in M9.
## How to run

```powershell
$env:HEMOU_RUN_BENCHMARKS = "1"
$env:HEMOU_BENCH_CHUNKS_PER_PROFILE = "3000"   # default 10000
dotnet test tests\Hemou.Infrastructure.Tests --filter "FullyQualifiedName~MultiProfileRouterBenchmarkTests" --logger "console;verbosity=detailed"
```

If `HEMOU_RUN_BENCHMARKS` is not set to `1`, the test returns immediately, so normal CI stays fast.

## Setup

| Item | Value |
| --- | --- |
| Hardware | Windows developer workstation; Docker Desktop Linux VM limited to **4.81 GB RAM** |
| Database | Testcontainers `pgvector/pgvector:pg17`, all migrations applied, `ANALYZE` after seeding |
| Dataset | 3,000 chunks per profile (9,000 total), 50 chunks per document. `docs` uses 1024-dim vectors; `code` and `api_specs` use 768-dim. Vectors are random unit vectors; text is 40 words drawn from a 20-word domain vocabulary, so full-text search matches broadly (worst case). Every 10th document is restricted to another principal. |
| Query embedding | Deterministic in-process fake per profile model, so model inference time is **excluded**. |
| Concurrency | 1 (sequential), `MaxConcurrentBranches=3`, `PerProfileCandidateLimit=40` |
| Sampling | 10 warm-up iterations, then 200 measured iterations of the end-to-end `ISender.Send(HybridSearchQuery)` |
| Contention | Another worktree's full Testcontainers test suite was running on the same Docker VM at the same time, so these numbers are pessimistic. |

## Results (measured 2026-12-02, M9 Phase B)

| Metric | Value |
| --- | --- |
| Search latency p50 | 202.5 ms |
| Search latency **p95** | **386.6 ms** (target < 500 ms) |
| Search latency p99 / max | 493.4 ms / 535.1 ms |
| Test host working set (peak) | 147 MB |
| Managed heap delta over 200 searches | 2 MB |
| Profiles present in fused hits | `api_specs`, `code`, `docs` |

## Not measured here

- **CPU TTFT (< 8 s target):** not measured in this benchmark, because it needs a real LLM. Measure it end to end against the docker compose stack (`docker compose up`) by timing the first `delta` SSE event of `POST /api/chat/stream`. The M7 C5 performance harness owns the PRD-scale TTFT and 100k-chunk numbers.
- **Whole-stack RAM within 4.8 GB:** the Docker VM is capped at 4.81 GB and the benchmark completed inside it, but the Postgres container's own peak RSS was not captured in this run. A first attempt at 10,000 chunks per profile was invalidated: its Testcontainers instance was removed while another suite was running concurrently.
- **Real embedding latency per profile:** excluded by design. With LLM classification off, Auto fallback adds one query embedding call per profile, run in parallel up to `MaxConcurrentBranches`.
