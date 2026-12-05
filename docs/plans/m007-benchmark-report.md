# M7 PRD Performance Benchmark Report (`NFR-PERF-1`)

> Recorded from `tests/Hemou.Performance.Tests/PrdPerformanceBenchmarkTests.cs` (`[Trait("Category", "Performance")]`, excluded from default CI).
> All numbers below are **actual measured results**, including misses.

---

## 1. Environment & Methodology

| Parameter | Value |
| :--- | :--- |
| **Host OS** | Windows (Docker Desktop WSL2 backend) |
| **Docker RAM Budget** | 4.81 GB (`pgvector/pgvector:pg17` Testcontainers) |
| **Runtime** | .NET 10.0 (`net10.0`) |
| **100k-Chunk Dataset** | 1,000 documents × 100 chunks = **100,000 rows** in `retrieval.chunks`, 1024-dim normalized float vectors (`qwen3-embedding:0.6b` shape), `english` FTS `tsvector`, single ACL principal `group:engineering` |
| **Warm-up** | 5 warm-up queries before timing |
| **Sampling** | 30 sequential queries (concurrency = 1) for DB-only and End-to-End (excl. LLM); 100 synthetic PDF pages for CPU ingestion; 5 requests for TTFT |

---

## 2. Measured Results

| Metric | PRD Target | Measured Result | Status | Notes |
| :--- | :--- | :--- | :--- | :--- |
| **100k-Chunk Search DB-Only p95** | `< 500 ms` | **8,827.63 ms** | **MISS** | `retrieval.chunks.embedding` is untyped `vector` without an HNSW index on `vector(1024)` in M1–M6 schema, so Postgres performs a sequential scan over 100k × 1024-dim rows inside 4.81 GB Docker RAM. |
| **100k-Chunk Search End-to-End p95 (excl. LLM)** | `< 500 ms` | **6,070.05 ms** | **MISS** | Dominated by the same unindexed DB vector scan; `RrfFusionRanker` + passthrough reranker overhead is `< 5 ms`. |
| **CPU Ingestion Throughput (excl. OCR)** | `>= 50 pages/min` | **22,034.8 pages/min** (`272.3 ms` for 100 pages) | **PASS** | Measured with `PdfPigDocumentParser` + `StructureAwareChunker` + `CharsPerTokenTokenCounter` on CPU (excludes embedding HTTP calls & OCR). |
| **CPU TTFT p95 (`llama3.2:3b`, `num_ctx: 4096`)** | `< 8 s` | **> 30,000 ms (timed out)** | **MISS / TIMEOUT** | Local Ollama (`127.0.0.1:11434`) was reachable on `/api/tags` but cold model load / CPU inference on `/api/generate` exceeded the 30 s `HttpClient.Timeout`. |

---

## 3. Follow-Up Recommendations (Out of Phase B Scope)

1. Add a partial/expression HNSW index on `retrieval.chunks` (e.g., `((embedding::vector(1024))) vector_cosine_ops` for `index_profile = 'docs'`) in a future migration to bring 100k-chunk DB-only search p95 under 500 ms.
2. Pre-warm `llama3.2:3b` (`OLLAMA_KEEP_ALIVE`) before measuring CPU TTFT.
